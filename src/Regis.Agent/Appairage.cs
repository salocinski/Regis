using System.Security.Cryptography;
using System.Text;

namespace Regis.Agent;

/// <summary>Un seul téléphone appairé à la fois : un nouvel appairage remplace le précédent.</summary>
public sealed class Appairage(string dossier, TimeProvider horloge)
{
    private const int EssaisMax = 5;
    private readonly string _fichier = Path.Combine(dossier, "appareil.txt");
    private readonly Lock _verrou = new();
    private string? _code;
    private DateTimeOffset _expiration;
    private int _essais;

    public bool UnAppareilEstAppaire => File.Exists(_fichier);

    /// <summary>Ouvre une fenêtre d'appairage. Appelé seulement depuis le PC.</summary>
    public string OuvrirCode()
    {
        lock (_verrou)
        {
            _code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
            _expiration = horloge.GetUtcNow().AddMinutes(5);
            _essais = 0;
            return _code;
        }
    }

    /// <summary>Rend le jeton de l'appareil si le code est bon, sinon null.</summary>
    public string? Appairer(string? code)
    {
        lock (_verrou)
        {
            if (_code is null || horloge.GetUtcNow() > _expiration)
                return null;
            if (!Egaux(code ?? "", _code))
            {
                if (++_essais >= EssaisMax)
                    _code = null;
                return null;
            }
            _code = null;
            var jeton = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            File.WriteAllText(_fichier, Empreinte(jeton));
            return jeton;
        }
    }

    public bool Autorise(string? jeton)
    {
        if (string.IsNullOrEmpty(jeton))
            return false;
        lock (_verrou)
            return File.Exists(_fichier) && Egaux(Empreinte(jeton), File.ReadAllText(_fichier).Trim());
    }

    private static string Empreinte(string jeton) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(jeton)));

    private static bool Egaux(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
