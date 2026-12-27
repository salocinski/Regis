using System.Diagnostics;
using System.Text.Json;

namespace Regis.Agent;

/// <summary>Un bouton a soit une cible à lancer, soit une action intégrée, soit un raccourci clavier.</summary>
public sealed record Bouton(string Id, string Libelle, string? Cible = null, string? Icone = null, string? Arguments = null, string? Action = null, string? Touches = null);

/// <summary>Lit regis.json. Aucune écriture hors création de l'exemple : seul le propriétaire modifie ce fichier.</summary>
public sealed class Boutons(string dossier)
{
    private sealed record Fichier(List<Bouton?>? Boutons);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public const string Exemple = """
        {
          // Boutons de Regis. Chaque bouton a soit "cible" (application, fichier ou site http/https),
          // soit "action" (commande intégrée : "micro" coupe ou réactive le micro),
          // soit "touches" (raccourci clavier envoyé au PC, ex. "Ctrl+Alt+M").
          // Dans les chemins Windows, écrire / ou \\ (jamais un seul \).
          "boutons": [
            { "id": "bloc-notes", "libelle": "Bloc-notes", "icone": "📝", "cible": "notepad.exe" },
            { "id": "calculatrice", "libelle": "Calculatrice", "icone": "🧮", "cible": "calc.exe" },
            { "id": "site", "libelle": "Site web", "icone": "🌐", "cible": "https://example.org" },
            { "id": "micro", "libelle": "Micro", "icone": "🎤", "action": "micro" },
            { "id": "capture", "libelle": "Capture", "icone": "📸", "touches": "Win+Maj+S" }
          ]
        }
        """;

    public string Chemin { get; } = Path.Combine(dossier, "regis.json");

    public DateTime Version => File.GetLastWriteTimeUtc(Chemin);

    public void CreerExempleSiAbsent()
    {
        if (!File.Exists(Chemin))
            File.WriteAllText(Chemin, Exemple);
    }

    /// <summary>Relit le fichier à chaque appel.</summary>
    /// <exception cref="InvalidDataException">Fichier illisible ou invalide.</exception>
    public IReadOnlyList<Bouton> Lire()
    {
        Fichier? fichier;
        try
        {
            fichier = JsonSerializer.Deserialize<Fichier>(File.ReadAllText(Chemin), Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvalidDataException($"{Chemin} : {e.Message}", e);
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var boutons = new List<Bouton>();
        foreach (var b in fichier?.Boutons ?? throw new InvalidDataException($"{Chemin} : liste \"boutons\" absente."))
        {
            if (b is null || string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Libelle))
                throw new InvalidDataException($"{Chemin} : chaque bouton exige id et libelle.");
            if (new[] { b.Cible, b.Action, b.Touches }.Count(v => v is not null) != 1 || b.Cible is { } c && string.IsNullOrWhiteSpace(c))
                throw new InvalidDataException($"{Chemin} : « {b.Id} » : indiquer soit \"cible\", soit \"action\", soit \"touches\" (exactement l'un des trois).");
            if (b.Action is not (null or "micro"))
                throw new InvalidDataException($"{Chemin} : « {b.Id} » : action inconnue « {b.Action} » (acceptée : \"micro\").");
            if (!ids.Add(b.Id))
                throw new InvalidDataException($"{Chemin} : id en double « {b.Id} ».");
            if (b.Cible is not null && !CibleAcceptee(b.Cible))
                throw new InvalidDataException($"{Chemin} : « {b.Id} » : seuls les sites http et https sont acceptés.");
            if (b.Touches is not null)
            {
                try
                {
                    Clavier.Analyser(b.Touches);
                }
                catch (InvalidDataException e)
                {
                    throw new InvalidDataException($"{Chemin} : « {b.Id} » : {e.Message}", e);
                }
            }
            boutons.Add(b);
        }
        return boutons;
    }

    private static bool CibleAcceptee(string cible) =>
        !Uri.TryCreate(cible, UriKind.Absolute, out var uri)
        || uri.IsFile || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    public static void Lancer(Bouton bouton)
    {
        using var _ = Process.Start(Preparer(bouton));
    }

    /// <summary>Séparé du lancement pour être testé sans rien démarrer.</summary>
    public static ProcessStartInfo Preparer(Bouton bouton)
    {
        var cible = Environment.ExpandEnvironmentVariables(bouton.Cible!);
        return new ProcessStartInfo(cible)
        {
            UseShellExecute = true,
            Arguments = bouton.Arguments ?? "",
            WorkingDirectory = Path.IsPathFullyQualified(cible) ? Path.GetDirectoryName(cible) ?? "" : "",
        };
    }
}
