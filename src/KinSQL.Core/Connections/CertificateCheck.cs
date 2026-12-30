using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace KinSQL.Core.Connections;

/// <summary>
/// Checks that a certificate was given to the server by somebody who is trusted. It is the same
/// for all the databases, also when the server is reached through a tunnel and has another address.
/// </summary>
public static class CertificateCheck
{
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    /// <param name="name">The server that the user wrote. If it is null, the certificate can be of another one.</param>
    /// <param name="authorityFile">Who is trusted, in a PEM file. If it is empty, who the system trusts.</param>
    public static bool IsTrusted(X509Certificate? certificate, X509Chain? received, SslPolicyErrors errors, string? name, string authorityFile)
    {
        if (certificate == null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)) return false;
        using var copy = certificate is X509Certificate2 ? null : X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        var server = copy ?? (X509Certificate2)certificate;
        if (name != null && !server.MatchesHostname(name)) return false;

        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuthentication));
        // What the server sent can complete the chain, but it is not trusted for that.
        foreach (var element in received?.ChainElements ?? Enumerable.Empty<X509ChainElement>()) chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        if (received != null) chain.ChainPolicy.ExtraStore.AddRange(received.ChainPolicy.ExtraStore);
        if (authorityFile.Length > 0)
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.ImportFromPemFile(authorityFile);
            if (chain.ChainPolicy.CustomTrustStore.Count == 0) return false;
        }
        return chain.Build(server);
    }
}
