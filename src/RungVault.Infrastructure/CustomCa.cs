using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace RungVault.Infrastructure;

/// <summary>Lets an installation trust an internal certificate authority for the sync server, and nothing else.</summary>
public static class CustomCa
{
    /// <summary>Accepts a server certificate that is valid, or whose only problem is an unknown issuer that chains to one of <paramref name="roots"/>.</summary>
    public static bool Validate(X509Certificate2? cert, SslPolicyErrors errors, X509Certificate2Collection roots, X509Certificate2Collection? intermediates = null)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (cert is null || roots.Count == 0) return false;
        if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0) return false; // wrong host name or no certificate: never accepted
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        if (intermediates is not null) chain.ChainPolicy.ExtraStore.AddRange(intermediates);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(cert);
    }

    public static HttpClient CreateClient(string serverUrl, string? caFile)
    {
        var handler = new SocketsHttpHandler();
        if (!string.IsNullOrWhiteSpace(caFile))
        {
            var roots = new X509Certificate2Collection();
            roots.ImportFromPemFile(caFile);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                Validate(cert as X509Certificate2, errors, roots);
        }
        return new HttpClient(handler) { BaseAddress = new Uri(serverUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(30) };
    }
}
