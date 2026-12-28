using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using RDPManager.Core.Connections;
using RDPManager.Desktop.ViewModels;
using Xunit;

namespace RDPManager.Desktop.Tests;

/// <summary>What a session's card says while the pointer rests on its tab.</summary>
public sealed class SessionCardTests : IDisposable
{
    private readonly Simulation _simulation = new() { Identity = Simulation.Trusted };
    private readonly TestContext _context;

    public SessionCardTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        _context = new TestContext(services: _simulation.Services);
        _context.Dialogs.OnPromptCredentials = p =>
        {
            p.UserName = @"CORP\admin";
            p.Password = "x";
            return true;
        };
    }

    private MainViewModel ViewModel => _context.ViewModel;

    public void Dispose() => _context.Dispose();

    private SessionViewModel Connect(ConnectionSettings? settings = null)
    {
        _context.Library.Update(l => l with
        {
            Connections = [new ConnectionEntry { Id = Guid.NewGuid(), Name = "Files", Host = "files.corp", Overrides = settings ?? ConnectionSettings.Empty }],
        });
        Dispatcher.UIThread.RunJobs();
        ViewModel.ConnectCommand.Execute(ViewModel.RootNodes.OfType<ConnectionNodeViewModel>().Single());
        Dispatcher.UIThread.RunJobs();
        return ViewModel.Sessions.Single();
    }

    private void SignIn()
    {
        _simulation.Engine.SignIn(1920, 1080);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Connected_ItShowsWhatIsMeasured_AndAsksNothing()
    {
        var session = Connect();
        SignIn();
        Assert.Null(session.NetworkDetail);
        _simulation.Engine.Measure(12, 84_300);

        Assert.Equal("12 ms, 84 Mbit/s", session.NetworkDetail);
        _simulation.Engine.Measure(0, -1); // the same room, not measured yet
        Assert.Equal("< 1 ms", session.NetworkDetail);
        Assert.Equal("192.0.2.10:3389", session.AddressDetail);
        Assert.Equal("files.corp", session.HostDetail);
        Assert.StartsWith("simulated, self-signed", session.CertificateDetail, StringComparison.Ordinal);
        Assert.EndsWith("trusted", session.CertificateDetail, StringComparison.Ordinal);
        Assert.Null(session.RouteDetail);
        Assert.Null(session.SharedDetail); // the clipboard is the usual

        await session.CheckPortAsync();
        Assert.Empty(_simulation.PortChecks);
        Assert.Null(session.PortDetail);
        Assert.Null(session.LastSessionDetail);
        Assert.Null(session.EndedDetail);
    }

    [AvaloniaTheory]
    [InlineData(850, "850 kbit/s")]
    [InlineData(5_298, "5.3 Mbit/s")]
    [InlineData(1_000_000, "1000 Mbit/s")]
    public void Bandwidth_IsReadable(int kilobits, string expected)
    {
        var session = Connect();
        SignIn();
        _simulation.Engine.Measure(1, kilobits);
        Assert.Equal($"1 ms, {expected}", session.NetworkDetail);
    }

    [AvaloniaFact]
    public async Task Ended_ItTellsWhyAndWhetherTheComputerAnswers_NotTooOften()
    {
        var session = Connect(new ConnectionSettings { RedirectPrinters = true });
        SignIn();
        Assert.Equal("clipboard, printers", session.SharedDetail);
        _simulation.Engine.Drop(3, 5, "Another user connected.");
        Dispatcher.UIThread.RunJobs();

        Assert.True(session.CanReconnect);
        Assert.Contains("(code 3, 5)", session.EndedDetail, StringComparison.Ordinal);
        Assert.Matches(@"^Today, .+, for \d+ s$", session.LastSessionDetail);
        Assert.Null(session.NetworkDetail);
        Assert.Null(session.AddressDetail);
        Assert.Null(session.SharedDetail);

        await session.CheckPortAsync();
        await session.CheckPortAsync();
        Assert.Equal(("192.0.2.10", 3389), Assert.Single(_simulation.PortChecks));
        Assert.Equal("3389 open, 3 ms", session.PortDetail);
    }

    [AvaloniaFact]
    public async Task AComputerThatIsAway_IsSaidToBe()
    {
        _simulation.Identity = Simulation.Unreachable;
        _simulation.PortAnswer = null;
        var session = Connect();
        Assert.True(session.IsFailed);
        await session.CheckPortAsync();
        Assert.Equal("3389 no answer", session.PortDetail);
        Assert.Equal(session.ErrorText, session.EndedDetail);
    }

    [AvaloniaFact]
    public async Task BehindAGateway_TheComputerIsNotAsked()
    {
        var session = Connect(new ConnectionSettings { GatewayHost = "gw.corp" });
        SignIn();
        Assert.Equal("gw.corp", session.RouteDetail);
        _simulation.Engine.Drop(3, 5);
        Dispatcher.UIThread.RunJobs();
        await session.CheckPortAsync();
        Assert.Empty(_simulation.PortChecks);
    }

    [AvaloniaFact]
    public void TheLastSession_IsRemembered_AsLongAsTheConnectionExists()
    {
        var session = Connect();
        SignIn();
        var id = session.Entry.Id;
        Assert.InRange(DateTimeOffset.Now - _context.Settings.Current.LastConnected[id], TimeSpan.Zero, TimeSpan.FromMinutes(1));

        var next = new MainViewModel(_context.Library, _context.Settings, _context.Dialogs, _context.Paths, _simulation.Services);
        var reopened = new SessionViewModel(next, session.Entry);
        reopened.MarkReopened();
        Assert.StartsWith("Today, ", reopened.LastSessionDetail, StringComparison.Ordinal);
        Assert.Null(reopened.EndedDetail);

        // Another connection signs in: what is known about a deleted one goes.
        ViewModel.CloseSessionCommand.Execute(session);
        Connect();
        SignIn();
        Assert.DoesNotContain(id, _context.Settings.Current.LastConnected.Keys);
    }
}
