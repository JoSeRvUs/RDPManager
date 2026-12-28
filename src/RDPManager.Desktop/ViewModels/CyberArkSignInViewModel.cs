using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RDPManager.Integrations.CyberArk;
using Serilog;

namespace RDPManager.Desktop.ViewModels;

public enum CyberArkSignInStage
{
    Details,

    Browser,

    Pin,
}

/// <summary>
/// Signing in to CyberArk: tenant and account here, everything else in the system browser. The app never sees a password.
/// </summary>
public sealed partial class CyberArkSignInViewModel : ObservableObject
{
    private readonly Func<CyberArkTenant, ICyberArkClient> _createClient;
    private readonly Action<Uri> _openBrowser;
    private Action? _cancelRunning;
    private TaskCompletionSource<string?>? _pinAnswer;
    private Uri? _browserAddress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetails), nameof(IsBrowser), nameof(IsPin), nameof(PrimaryText))]
    private CyberArkSignInStage _stage;

    [ObservableProperty]
    private string _tenant;

    [ObservableProperty]
    private string _userName;

    [ObservableProperty]
    private string _pin = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public CyberArkSignInViewModel(
        string? tenant, string? userName, bool tenantSetByPolicy, string? identityUrl,
        Func<CyberArkTenant, ICyberArkClient> createClient, Action<Uri> openBrowser, string? notice = null)
    {
        _tenant = tenant ?? string.Empty;
        _userName = userName ?? string.Empty;
        TenantSetByPolicy = tenantSetByPolicy;
        IdentityUrl = identityUrl;
        Notice = notice;
        _createClient = createClient;
        _openBrowser = openBrowser;
    }

    public bool TenantSetByPolicy { get; }

    public bool CanEditTenant => !TenantSetByPolicy;

    public string? IdentityUrl { get; }

    public string? Notice { get; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool IsDetails => Stage == CyberArkSignInStage.Details;

    public bool IsBrowser => Stage == CyberArkSignInStage.Browser;

    public bool IsPin => Stage == CyberArkSignInStage.Pin;

    public bool HasError => !string.IsNullOrEmpty(Error);

    public string PrimaryText => Stage == CyberArkSignInStage.Pin ? "Continue" : "Sign in";

    /// <summary>The signed-in client, once <see cref="SignInAsync"/> returned true. The caller owns it.</summary>
    public ICyberArkClient? Client { get; private set; }

    public CyberArkTenant? SignedInTenant { get; private set; }

    public async Task<bool> SignInAsync()
    {
        if (Stage == CyberArkSignInStage.Pin)
        {
            if (string.IsNullOrWhiteSpace(Pin))
            {
                Error = "PIN required";
                return false;
            }

            Error = null;
            _pinAnswer?.TrySetResult(Pin.Trim());
            return false; // the running sign-in goes on
        }

        if (Stage != CyberArkSignInStage.Details)
        {
            return false;
        }

        if (CyberArkTenant.Parse(Tenant, IdentityUrl) is not { } tenant)
        {
            Error = "Valid tenant required";
            return false;
        }

        if (string.IsNullOrWhiteSpace(UserName))
        {
            Error = "User name required";
            return false;
        }

        Error = null;
        var client = _createClient(tenant);
        using var running = new CancellationTokenSource();
        _cancelRunning = running.Cancel;
        var cancellation = running.Token;
        try
        {
            var signIn = await client.StartSignInAsync(UserName.Trim(), cancellation);
            _browserAddress = signIn.Address;
            Stage = CyberArkSignInStage.Browser;
            _openBrowser(signIn.Address);
            await client.CompleteSignInAsync(signIn, AskPinAsync, cancellation);
            Client = client;
            SignedInTenant = tenant;
            Log.Information("CyberArk: signed in to {Tenant} as {User}", tenant.Subdomain, client.SignedInUser);
            return true;
        }
        catch (CyberArkException ex)
        {
            client.Dispose();
            Stage = CyberArkSignInStage.Details;
            Pin = string.Empty;
            Error = ex.Problem == CyberArkProblem.SignInCancelled && cancellation.IsCancellationRequested ? null : ex.Message;
            Log.Information("CyberArk: sign-in to {Tenant} ended: {Problem} {Code} {Correlation}", tenant.Subdomain, ex.Problem, ex.ErrorCode, ex.CorrelationId);
            return false;
        }
        finally
        {
            _cancelRunning = null;
            _browserAddress = null;
        }
    }

    [RelayCommand]
    private void OpenBrowserAgain()
    {
        if (_browserAddress is { } address)
        {
            _openBrowser(address);
        }
    }

    public void Cancel()
    {
        _pinAnswer?.TrySetResult(null);
        _cancelRunning?.Invoke();
    }

    private async Task<string?> AskPinAsync(CancellationToken cancellation)
    {
        _pinAnswer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Pin = string.Empty;
        Stage = CyberArkSignInStage.Pin;
        using var registration = cancellation.Register(() => _pinAnswer.TrySetResult(null));
        var pin = await _pinAnswer.Task;
        Stage = CyberArkSignInStage.Browser;
        return pin;
    }
}
