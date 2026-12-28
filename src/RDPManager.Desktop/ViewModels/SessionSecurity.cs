using RDPManager.Core.Connections;

namespace RDPManager.Desktop.ViewModels;

public enum ServerIdentityState
{
    /// <summary>Only behind a gateway: the app can't see the certificate; the engine refuses servers it can't verify.</summary>
    NotChecked = 0,

    /// <summary>Windows trusts the certificate and it matches the host name.</summary>
    Verified = 1,

    /// <summary>Not trusted by Windows; the user accepted this exact certificate earlier ("Don't ask again").</summary>
    Remembered = 2,

    /// <summary>Not trusted by Windows; the user accepted it for this connection only.</summary>
    AcceptedOnce = 3,
}

/// <summary>How a session is protected, in words. The engine's own warnings are off, so the app has to show it.</summary>
public sealed record SessionSecurity
{
    public ServerIdentityState Identity { get; init; }

    /// <summary>Of the certificate the user saw: a restored session must meet the same one.</summary>
    public string? Thumbprint { get; init; }

    /// <summary>The certificate in a few words: whose, by whom, until when, and whether Windows trusts it.</summary>
    public string? CertificateText { get; init; }

    public static string? Describe(System.Security.Cryptography.X509Certificates.X509Certificate2? certificate, ServerIdentityState state)
    {
        if (certificate is null)
        {
            return null;
        }

        var name = certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, forIssuer: false);
        var issuer = certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, forIssuer: true);
        var by = certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData) ? "self-signed" : $"by {issuer}";
        var trust = state == ServerIdentityState.Verified ? "trusted" : state == ServerIdentityState.Remembered ? "remembered" : "accepted once";
        return $"{name}, {by}\nUntil {certificate.NotAfter:d}, {trust}";
    }

    /// <summary>The engine insists on Network Level Authentication (the password can't be collected by an impostor).</summary>
    public bool NlaEnforced { get; init; }

    public string? Gateway { get; init; }

    /// <summary>The CyberArk gateway or PSM server the session goes through, signed in with a short-lived token (no password here).</summary>
    public string? ThroughCyberArk { get; init; }

    /// <summary>The account CyberArk signed in with: a lost session comes back with the same, whatever was changed meanwhile.</summary>
    public CyberArkAccess? CyberArkAccess { get; init; }

    public bool IsThroughCyberArk => ThroughCyberArk is not null;

    public CyberArkRoute CyberArkRoute { get; init; }

    public bool IsThroughCyberArkGateway => IsThroughCyberArk && CyberArkRoute == CyberArkRoute.InfrastructureAccess;

    public IReadOnlyList<string> Shared { get; init; } = [];

    public string SignInText => IsThroughCyberArkGateway
        ? "CyberArk token"
        : IsThroughCyberArk
        ? $"CyberArk ticket, PSM {ThroughCyberArk}"
        : NlaEnforced
            ? "NLA"
            : "No NLA";

    /// <summary>Like "20:86:93:46": enough to compare by eye; the full value is in the tooltip.</summary>
    public static string? Shorten(string? thumbprint) => thumbprint is { Length: >= 16 }
        ? string.Join(':', Enumerable.Range(0, 8).Select(i => thumbprint.Substring(i * 2, 2).ToUpperInvariant()))
        : thumbprint;

    public static IReadOnlyList<string> SharedBy(ConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var shared = new List<string>();
        Add(settings.RedirectClipboard ?? true, "clipboard");
        Add(settings.RedirectPrinters ?? false, "printers");
        Add(settings.RedirectSmartCards ?? false, "smart cards");
        Add(settings.RedirectMicrophone ?? false, "microphone");
        return shared;

        void Add(bool on, string name)
        {
            if (on)
            {
                shared.Add(name);
            }
        }
    }
}
