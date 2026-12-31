using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace Regis.Agent;

/// <summary>Un bouton a soit une cible à lancer, soit une action intégrée, soit un raccourci clavier.</summary>
public sealed record Bouton(string Id, string Libelle, string? Cible = null, string? Icone = null, string? Arguments = null, string? Action = null, string? Touches = null);

public sealed record Configuration(IReadOnlyList<Bouton> Boutons, IReadOnlyDictionary<string, string> PagesParApplication);

/// <summary>Lit et écrit regis.json. Écrit seulement par l'éditeur, réservé au PC.</summary>
public sealed class Boutons(string dossier)
{
    private sealed record Fichier(List<Bouton?>? Boutons, Dictionary<string, string?>? PagesParApplication);

    private static readonly JsonSerializerOptions Ecriture = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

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
    public IReadOnlyList<Bouton> Lire() => LireConfiguration().Boutons;

    public Configuration LireConfiguration()
    {
        try
        {
            return Analyser(File.ReadAllText(Chemin));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{Chemin} : {e.Message}", e);
        }
    }

    /// <summary>Valide puis remplace regis.json ; l'ancien est gardé dans regis.json.bak.</summary>
    /// <exception cref="InvalidDataException">Contenu refusé : rien n'est écrit.</exception>
    public void Enregistrer(string json)
    {
        var configuration = Analyser(json);
        // Refusé à l'enregistrement seulement : un fichier existant reste lisible.
        if (configuration.Boutons.FirstOrDefault(b => b.Icone?.EndsWith(".png", StringComparison.OrdinalIgnoreCase) == true
                && !NomImage(b.Icone)) is { } fautif)
            throw new InvalidDataException($"« {fautif.Libelle} » : nom d'image en minuscules, chiffres ou tirets (exemple : mon-icone.png).");
        var temporaire = Chemin + ".tmp";
        File.WriteAllText(temporaire, JsonSerializer.Serialize(configuration, Ecriture));
        if (File.Exists(Chemin))
        {
            // « .origine » n'est jamais réécrit : il garde les commentaires d'avant le premier enregistrement.
            if (!File.Exists(Chemin + ".origine"))
                File.Copy(Chemin, Chemin + ".origine");
            File.Copy(Chemin, Chemin + ".bak", true);
        }
        File.Move(temporaire, Chemin, true);
    }

    public static bool NomImage(string nom) => Regex.IsMatch(nom, @"^[a-z0-9-]+\.png\z");

    private Configuration Analyser(string json)
    {
        Fichier? fichier;
        try
        {
            fichier = JsonSerializer.Deserialize<Fichier>(json, Options);
        }
        catch (JsonException e)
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
        var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (application, page) in fichier.PagesParApplication ?? [])
        {
            if (string.IsNullOrWhiteSpace(application) || page is not ("accueil" or "audio" or "actions") || !pages.TryAdd(application, page))
                throw new InvalidDataException($"{Chemin} : « {application} » : application en double ou page inconnue (accueil, audio, actions).");
        }
        return new(boutons, pages);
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
