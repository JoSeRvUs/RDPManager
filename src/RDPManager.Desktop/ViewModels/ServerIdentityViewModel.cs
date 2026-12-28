using CommunityToolkit.Mvvm.ComponentModel;

namespace RDPManager.Desktop.ViewModels;

/// <summary>
/// The app's own question about an unverified certificate, asked before the engine connects: nothing has been sent yet.
/// </summary>
public sealed partial class ServerIdentityViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _rememberChoice;

    // hasChanged: the user remembered a different certificate for this computer earlier.
    public ServerIdentityViewModel(string connectionName, string address, RDPManager.Rdp.ServerIdentityResult identity, bool hasChanged = false)
    {
        ArgumentNullException.ThrowIfNull(identity);
        Title = $"Connect to {connectionName}";
        Address = address;
        CertificateName = identity.Certificate?.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.DnsName, forIssuer: false);
        Problems = identity.Problems.Count > 0 ? identity.Problems : ["Certificate not verifiable"];
        Thumbprint = identity.Thumbprint;
        HasChanged = hasChanged;
        Headline = hasChanged ? "Certificate changed" : "Certificate not trusted";
    }

    public bool HasChanged { get; }

    public string Headline { get; }

    /// <summary>SHA-256 fingerprint of the certificate (pinned with "Remember certificate").</summary>
    public string? Thumbprint { get; }

    public string? ShortThumbprint => SessionSecurity.Shorten(Thumbprint);

    public bool HasThumbprint => Thumbprint is not null;

    public string Title { get; }

    public string Address { get; }

    public string? CertificateName { get; }

    public bool HasCertificateName => CertificateName is not null;

    public IReadOnlyList<string> Problems { get; }

    public string ProblemText => string.Join(Environment.NewLine, Problems);
}
