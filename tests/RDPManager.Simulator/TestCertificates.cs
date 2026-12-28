using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RDPManager.Simulator;

/// <summary>Self-signed server certificates, created in memory. They are never installed on the machine.</summary>
public static class TestCertificates
{
    public static X509Certificate2 Create(string dnsName, bool expired = false)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={dnsName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(dnsName);
        request.CertificateExtensions.Add(names.Build());
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-30), expired ? now.AddDays(-1) : now.AddDays(30));

        // Schannel needs a key that came from a PFX.
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), password: null);
    }
}
