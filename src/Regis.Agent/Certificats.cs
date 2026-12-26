using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Regis.Agent;

/// <summary>Autorité de certification locale et certificat serveur, sans toucher au magasin Windows.</summary>
public static class Certificats
{
    /// <summary>Crée regis-ca.crt (à installer sur le téléphone) et serveur.pfx s'ils manquent.</summary>
    public static X509Certificate2 ChargerOuCreer(string dossier, IReadOnlyList<IPAddress> adresses)
    {
        var pfx = Path.Combine(dossier, "serveur.pfx");
        var ca = Path.Combine(dossier, "regis-ca.crt");
        if (!File.Exists(pfx) || !File.Exists(ca))
            Creer(pfx, ca, adresses);
        // shortcut: clé serveur sans mot de passe, protégée par les droits du profil Windows ; DPAPI si le PC devient partagé.
        return X509CertificateLoader.LoadPkcs12FromFile(pfx, null);
    }

    private static void Creer(string pfx, string ca, IReadOnlyList<IPAddress> adresses)
    {
        var debut = DateTimeOffset.UtcNow.AddDays(-1);
        var fin = debut.AddYears(5);

        // La clé de l'autorité n'est jamais écrite : personne ne peut émettre d'autre certificat
        // que le téléphone accepterait. Contrepartie : un renouvellement impose de réinstaller.
        using var cleCa = RSA.Create(3072);
        var demandeCa = new CertificateRequest($"CN=Regis CA ({Environment.MachineName})", cleCa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        demandeCa.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        demandeCa.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        demandeCa.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(demandeCa.PublicKey, false));
        using var autorite = demandeCa.CreateSelfSigned(debut, fin);

        using var cle = RSA.Create(2048);
        var demande = new CertificateRequest($"CN={Environment.MachineName}", cle,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var noms = new SubjectAlternativeNameBuilder();
        noms.AddDnsName("localhost");
        noms.AddDnsName(Environment.MachineName);
        noms.AddDnsName(Environment.MachineName + ".local");
        noms.AddIpAddress(IPAddress.Loopback);
        foreach (var adresse in adresses)
            noms.AddIpAddress(adresse);
        demande.CertificateExtensions.Add(noms.Build());
        demande.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        demande.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        demande.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        demande.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(autorite, true, false));
        using var emis = demande.Create(autorite, debut, fin, RandomNumberGenerator.GetBytes(16));
        using var serveur = emis.CopyWithPrivateKey(cle);

        File.WriteAllBytes(ca, autorite.Export(X509ContentType.Cert));
        File.WriteAllBytes(pfx, serveur.Export(X509ContentType.Pkcs12));
    }

    /// <summary>Adresses IPv4 du PC sur le réseau, celles avec une passerelle en premier.</summary>
    public static List<IPAddress> AdressesLocales() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(i => i.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Count > 0)
            .SelectMany(p => p.UnicastAddresses)
            .Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();

    public static bool Couvre(X509Certificate2 certificat, IPAddress adresse) =>
        certificat.Extensions.OfType<X509SubjectAlternativeNameExtension>()
            .Any(e => e.EnumerateIPAddresses().Contains(adresse));
}
