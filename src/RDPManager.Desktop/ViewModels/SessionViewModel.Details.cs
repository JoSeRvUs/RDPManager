using System.Globalization;
using RDPManager.Rdp;

namespace RDPManager.Desktop.ViewModels;

/// <summary>What the session's card says: measured and technical, nothing the window shows anyway.</summary>
public sealed partial class SessionViewModel
{
    /// <summary>While the card is open again and again, the port is asked at most this often.</summary>
    private static readonly TimeSpan PortCheckPause = TimeSpan.FromSeconds(10);

    private NetworkQuality? _network;
    private (DateTime At, TimeSpan? After, int Reason, int? Extended)? _ended;
    private string? _portText;
    private DateTime _portCheckedAt;

    public string? HostDetail => HasOwnAddress ? Entry.Host : null;

    /// <summary>Where the session really goes: the address the name led to.</summary>
    public string? AddressDetail => ConnectAddress is { } address && (IsConnected || IsConnecting)
        ? $"{(address.Contains(':', StringComparison.Ordinal) ? $"[{address}]" : address)}:{Entry.Port}"
        : null;

    public string? UserDetail => UserText ?? (string.IsNullOrEmpty(Entry.UserName) ? null
        : string.IsNullOrEmpty(Entry.Domain) ? Entry.UserName : $@"{Entry.Domain}\{Entry.UserName}");

    public string? RouteDetail => Security?.ThroughCyberArk is { } cyberArk ? $"CyberArk, {cyberArk}" : Security?.Gateway;

    public string? NetworkDetail => IsConnected && _network is { } n
        ? (n.RoundTripMilliseconds > 0 ? $"{n.RoundTripMilliseconds} ms" : "< 1 ms") + (n.KilobitsPerSecond > 0 ? $", {Bandwidth(n.KilobitsPerSecond)}" : null)
        : null;

    public string? DisplayDetail => IsConnected && RemoteSizeText.Length > 0 ? RemoteSizeText : null;

    public string? SignInDetail => IsConnected ? Security?.SignInText : null;

    public string? CertificateDetail => IsConnected ? Security?.CertificateText : null;

    /// <summary>What the computer can use of this one, when that is more than the usual clipboard.</summary>
    public string? SharedDetail => IsConnected && Security is { Shared: var shared } && !shared.SequenceEqual(["clipboard"])
        ? shared.Count == 0 ? "None" : string.Join(", ", shared)
        : null;

    /// <summary>Not connected: whether the computer answers right now.</summary>
    public string? PortDetail => CanReconnect ? _portText : null;

    public string? LastSessionDetail => !CanReconnect ? null
        : _ended is { After: { } after } ended ? $"{When(ended.At)}, for {Duration(after)}"
        : Owner.LastConnected(Entry) is { } last ? When(last.LocalDateTime)
        : null;

    /// <summary>Why, with the engine's codes for the search on the web.</summary>
    public string? EndedDetail => !CanReconnect || IsReopened ? null
        : _ended is { } e && ErrorText != EndedHereText && ErrorText?.Contains("(code ", StringComparison.Ordinal) != true ? $"{ErrorText} (code {e.Reason}{(e.Extended is > 0 and var x ? $", {x}" : null)})"
        : ErrorText;

    /// <summary>Asks the computer whether it answers, while its card is open. Nothing is asked behind a gateway.</summary>
    internal async Task CheckPortAsync()
    {
        if (!CanReconnect || !Owner.IsReachedDirectly(Entry) || DateTime.UtcNow - _portCheckedAt < PortCheckPause)
        {
            return;
        }

        _portCheckedAt = DateTime.UtcNow;
        SetPortText($"{Entry.Port}, checking...");
        var time = await Owner.MeasurePortAsync(Entry);
        SetPortText(time is { } t ? $"{Entry.Port} open, {Math.Max(1, (int)Math.Round(t.TotalMilliseconds))} ms" : $"{Entry.Port} no answer");
    }

    private void SetPortText(string text)
    {
        _portText = text;
        OnPropertyChanged(nameof(PortDetail));
    }

    private void OnHostNetworkChanged(object? sender, NetworkQuality network)
    {
        _network = network;
        OnPropertyChanged(nameof(NetworkDetail));
    }

    private void RaiseDetails()
    {
        OnPropertyChanged(nameof(HostDetail));
        OnPropertyChanged(nameof(AddressDetail));
        OnPropertyChanged(nameof(UserDetail));
        OnPropertyChanged(nameof(RouteDetail));
        OnPropertyChanged(nameof(NetworkDetail));
        OnPropertyChanged(nameof(DisplayDetail));
        OnPropertyChanged(nameof(SignInDetail));
        OnPropertyChanged(nameof(CertificateDetail));
        OnPropertyChanged(nameof(SharedDetail));
        OnPropertyChanged(nameof(PortDetail));
        OnPropertyChanged(nameof(LastSessionDetail));
        OnPropertyChanged(nameof(EndedDetail));
    }

    private static string Bandwidth(int kilobits) => kilobits >= 1000
        ? $"{(kilobits / 1000d).ToString(kilobits >= 10_000 ? "0" : "0.0", CultureInfo.CurrentCulture)} Mbit/s"
        : $"{kilobits} kbit/s";

    private static string When(DateTime time) =>
        time.Date == DateTime.Today ? $"Today, {time:t}" : time.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {time:t}" : $"{time:d}, {time:t}";

    private static string Duration(TimeSpan time) =>
        time.TotalMinutes < 1 ? $"{(int)time.TotalSeconds} s" : time.TotalHours < 1 ? $"{(int)time.TotalMinutes} min" : $"{(int)time.TotalHours} h {time.Minutes} min";
}
