using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Sokol;

/// <summary>
/// Windows: a certificate authority (CA) of this server, and from it the certificate for https. Both are in the store of the computer, where only administrators get at the keys.
/// The PCs trust the CA once; after that a new certificate for the server needs nothing from them.
/// </summary>
static class Certificates
{
    static string Ca => $"CN=SOKOL CA ({Environment.MachineName})";
    const string Mark = "SOKOL https";

    static X509Store Store(StoreName name) { var s = new X509Store(name, StoreLocation.LocalMachine); s.Open(OpenFlags.ReadWrite); return s; }

    /// <summary>Makes what is missing. Returns the thumbprint for Windows, and writes the CA without its key for the PCs.</summary>
    public static string Make(string[] names, string file)
    {
        using var mine = Store(StoreName.My);
        var ca = mine.Certificates.FirstOrDefault(c => c.Subject == Ca && c.HasPrivateKey && c.NotAfter > DateTime.Now.AddYears(5));
        if (ca == null)
        {
            using var key = RSA.Create(3072);
            var r = new CertificateRequest(Ca, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            r.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
            r.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            r.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(r.PublicKey, false));
            using var made = r.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(15));
            ca = Keep(mine, made);
        }
        using var own = RSA.Create(2048);
        var s = new CertificateRequest($"CN={names[0]}", own, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (string n in names) if (IPAddress.TryParse(n, out var a)) san.AddIpAddress(a); else san.AddDnsName(n);
        s.CertificateExtensions.Add(san.Build());
        s.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        s.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        s.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new("1.3.6.1.5.5.7.3.1")], false));
        s.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        using var bare = s.Create(ca, DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5), RandomNumberGenerator.GetBytes(16));
        using var with = bare.CopyWithPrivateKey(own);
        Old(mine);
        var done = Keep(mine, with);
        done.FriendlyName = Mark;
        using (var roots = Store(StoreName.Root)) { using var open = X509CertificateLoader.LoadCertificate(ca.RawData); roots.Add(open); }       // this server trusts it too
        File.WriteAllText(file, ca.ExportCertificatePem());
        return done.Thumbprint;
    }

    static X509Certificate2 Keep(X509Store store, X509Certificate2 made)
    {
        var c = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
        store.Add(c);
        return c;
    }

    static void Old(X509Store mine) { foreach (var c in mine.Certificates.Where(c => c.FriendlyName == Mark || c.Issuer == Ca && c.Subject != Ca)) mine.Remove(c); }

    public static void Remove()
    {
        using var mine = Store(StoreName.My);
        Old(mine);
        foreach (var c in mine.Certificates.Where(c => c.Subject == Ca)) mine.Remove(c);
        using var roots = Store(StoreName.Root);
        foreach (var c in roots.Certificates.Where(c => c.Subject == Ca)) roots.Remove(c);
    }
}
