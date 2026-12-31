using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Regis.Agent;

public sealed record ApplicationInstallee(string Nom, string Chemin);

/// <summary>Jeton de l'éditeur, nouveau à chaque démarrage, affiché seulement dans la console du PC.</summary>
public sealed record JetonEditeur(string Valeur);

/// <summary>Nom du processus de la fenêtre active ; null si inconnu.</summary>
public delegate string? ApplicationActive();

/// <summary>
/// L'éditeur choisit ce que le PC exécute : il est réservé au PC (boucle locale, hôte local, jeton),
/// jamais au téléphone appairé.
/// </summary>
public static class Editeur
{
    public static bool Autorise(IPAddress? origine, string hote, string? recu, string jeton) =>
        origine is not null && IPAddress.IsLoopback(origine)
        && hote is "localhost" or "127.0.0.1"
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recu ?? ""), Encoding.UTF8.GetBytes(jeton));

    /// <summary>Raccourcis du menu Démarrer (les applications du Microsoft Store n'y sont pas).</summary>
    public static List<ApplicationInstallee> Applications(params string[] dossiers) =>
        dossiers.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.lnk",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            .Select(f => new ApplicationInstallee(Path.GetFileNameWithoutExtension(f), f))
            .DistinctBy(a => a.Nom, StringComparer.OrdinalIgnoreCase)
            .OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public static void MapEditeur(this WebApplication app)
    {
        app.MapGet("/editeur-api/config", (Boutons boutons) =>
        {
            try
            {
                var configuration = boutons.LireConfiguration();
                return Results.Ok(new
                {
                    configuration.Boutons,
                    configuration.PagesParApplication,
                    applications = Applications(
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                        Environment.GetFolderPath(Environment.SpecialFolder.Programs)),
                });
            }
            catch (InvalidDataException e)
            {
                return Results.Problem(e.Message);
            }
        });

        app.MapPost("/editeur-api/config", async (HttpRequest requete, Boutons boutons) =>
        {
            using var lecteur = new StreamReader(requete.Body);
            try
            {
                boutons.Enregistrer(await lecteur.ReadToEndAsync());
                return Results.NoContent();
            }
            catch (InvalidDataException e)
            {
                return Results.Problem(e.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(256 * 1024));
    }

    public static string? FenetreActive()
    {
        var fenetre = GetForegroundWindow();
        if (fenetre == 0 || GetWindowThreadProcessId(fenetre, out var id) == 0)
            return null;
        try
        {
            using var processus = Process.GetProcessById((int)id);
            return processus.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null; // Processus terminé entre-temps.
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint fenetre, out uint processus);
}
