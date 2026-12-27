using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Regis.Agent;

/// <summary>Volumes en pourcentage (0 à 100).</summary>
public sealed record VolumeApplication(string Id, string Nom, int Volume);

/// <param name="General">null : aucun périphérique de sortie.</param>
public sealed record EtatMixeur(int? General, IReadOnlyList<VolumeApplication> Applications);

public sealed record DemandeVolume(int? Volume);

public interface IAudio
{
    EtatMixeur Lire();

    /// <param name="application">Identifiant rendu par Lire ; null pour le volume général.</param>
    /// <returns>false si l'application (ou le périphérique) n'existe pas.</returns>
    bool Regler(string? application, int volume);
}

/// <summary>
/// Mixeur du périphérique de sortie par défaut (Core Audio). Les sessions d'un même programme sont regroupées.
/// Tout est relu à chaque appel : la liste suit les applications et les changements de périphérique.
/// </summary>
public sealed class AudioWindows(Func<MMDevice>? sortie = null) : IAudio
{
    private const string Systeme = "@systeme";

    public EtatMixeur Lire()
    {
        using var peripherique = Sortie();
        if (peripherique is null)
            return new(null, []);
        var applications = new Dictionary<string, VolumeApplication>();
        Parcourir(peripherique, (id, nom, session) =>
        {
            var volume = Pourcent(session.SimpleAudioVolume.Volume);
            if (!applications.TryGetValue(id, out var connue) || volume > connue.Volume)
                applications[id] = new(id, nom, volume);
        });
        return new(Pourcent(peripherique.AudioEndpointVolume.MasterVolumeLevelScalar),
            [.. applications.Values.OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase)]);
    }

    public bool Regler(string? application, int volume)
    {
        using var peripherique = Sortie();
        if (peripherique is null)
            return false;
        if (application is null)
        {
            peripherique.AudioEndpointVolume.MasterVolumeLevelScalar = volume / 100f;
            return true;
        }
        var trouvee = false;
        Parcourir(peripherique, (id, _, session) =>
        {
            if (id != application)
                return;
            session.SimpleAudioVolume.Volume = volume / 100f;
            trouvee = true;
        });
        return trouvee;
    }

    private MMDevice? Sortie()
    {
        try
        {
            if (sortie is not null)
                return sortie();
            using var enumerateur = new MMDeviceEnumerator();
            return enumerateur.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch (COMException)
        {
            return null; // Aucun périphérique de sortie.
        }
    }

    private static int Pourcent(float volume) => (int)Math.Round(volume * 100);

    private static void Parcourir(MMDevice peripherique, Action<string, string, AudioSessionControl> traiter)
    {
        var sessions = peripherique.AudioSessionManager.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            try
            {
                using var session = sessions[i];
                if (session.State == AudioSessionState.AudioSessionStateExpired)
                    continue;
                if (session.IsSystemSoundsSession)
                {
                    traiter(Systeme, "Sons système", session);
                    continue;
                }
                using var processus = Process.GetProcessById((int)session.GetProcessID);
                traiter(processus.ProcessName, Nom(processus), session);
            }
            catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException)
            {
                // Application fermée pendant le parcours : ignorée.
            }
        }
    }

    private static string Nom(Process processus)
    {
        try
        {
            var description = processus.MainModule?.FileVersionInfo.FileDescription;
            if (!string.IsNullOrWhiteSpace(description))
                return description;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            // Processus protégé : le nom du programme suffit.
        }
        return processus.ProcessName;
    }
}

public static class Mixeur
{
    /// <summary>Routes du mixeur ; sous /api, donc réservées à l'appareil appairé.</summary>
    public static void MapMixeur(this WebApplication app)
    {
        // Les tests enregistrent un faux IAudio : le vrai volume n'est jamais touché.
        var audio = app.Services.GetService<IAudio>() ?? new AudioWindows();

        app.MapGet("/api/mixeur", () => Executer(() => Results.Ok(audio.Lire())));
        app.MapPost("/api/mixeur/general", (DemandeVolume demande) => Regler(null, demande.Volume));
        app.MapPost("/api/mixeur/applications/{id}", (string id, DemandeVolume demande) => Regler(id, demande.Volume));

        IResult Regler(string? application, int? volume) => volume is >= 0 and <= 100
            ? Executer(() => audio.Regler(application, volume.Value) ? Results.NoContent() : Results.NotFound())
            : Results.BadRequest();

        IResult Executer(Func<IResult> action)
        {
            try
            {
                return action();
            }
            catch (Exception e)
            {
                app.Logger.LogError("Mixeur en échec : {Message}", e.Message);
                return Results.Problem("Échec : voir la console du PC.");
            }
        }
    }
}
