using System.Security.Cryptography;
using System.Text.Json;
using Windows.Media.Control;

namespace Regis.Agent;

public sealed record Morceau(string Titre, string Artiste, bool Lecture, byte[]? Pochette = null);

/// <summary>Lecture de Spotify. Interface pour que les tests ne pilotent jamais le vrai lecteur.</summary>
public interface IMedia
{
    /// <summary>Morceau en cours ; null si Spotify est fermé ou illisible. Ne lève pas d'erreur.</summary>
    Task<Morceau?> Lire();

    /// <summary>« lecture » (lecture ou pause), « precedent » ou « suivant » ; false si rien n'a été fait.</summary>
    Task<bool> Commander(string commande);
}

/// <summary>Commandes multimédia de Windows, limitées à la session de Spotify.</summary>
public sealed class MediaWindows : IMedia
{
    private static readonly TimeSpan Delai = TimeSpan.FromMilliseconds(800);

    public async Task<Morceau?> Lire()
    {
        try
        {
            return await LireSession().WaitAsync(Delai);
        }
        catch (Exception)
        {
            return null; // Spotify fermé pendant la lecture, ou service Windows indisponible.
        }
    }

    public async Task<bool> Commander(string commande)
    {
        if (await Session().WaitAsync(Delai) is not { } session)
            return false;
        var action = commande switch
        {
            "lecture" => session.TryTogglePlayPauseAsync(),
            "precedent" => session.TrySkipPreviousAsync(),
            "suivant" => session.TrySkipNextAsync(),
            _ => null,
        };
        return action is not null && await action.AsTask().WaitAsync(Delai);
    }

    private static async Task<GlobalSystemMediaTransportControlsSession?> Session()
    {
        var gestionnaire = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        // « Spotify.exe » (installateur) ou « SpotifyAB.SpotifyMusic_…!Spotify » (Microsoft Store).
        return gestionnaire.GetSessions().FirstOrDefault(s =>
            s.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<Morceau?> LireSession()
    {
        if (await Session() is not { } session)
            return null;
        var infos = await session.TryGetMediaPropertiesAsync();
        var lecture = session.GetPlaybackInfo().PlaybackStatus
            == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        byte[]? pochette = null;
        if (infos.Thumbnail is { } vignette)
        {
            using var flux = await vignette.OpenReadAsync();
            if (flux.Size <= RoutesMedia.TailleMaxPochette)
            {
                pochette = new byte[flux.Size];
                await flux.AsStreamForRead().ReadExactlyAsync(pochette);
            }
        }
        return new(infos.Title, infos.Artist, lecture, pochette);
    }
}

public static class RoutesMedia
{
    public const int TailleMaxPochette = 2 * 1024 * 1024;

    /// <summary>La pochette vient d'un programme tiers : JPEG ou PNG reconnus à leur signature, taille bornée.</summary>
    private static string? TypeImage(byte[]? image) => image switch
    {
        null or { Length: > TailleMaxPochette } => null,
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        _ => null,
    };

    /// <summary>État envoyé au téléphone ; « null » si Spotify est fermé. « pochette » change avec l'image.</summary>
    public static async Task<string> Etat(IMedia media) =>
        JsonSerializer.Serialize(await media.Lire() is not { } m ? null : new
        {
            titre = m.Titre,
            artiste = m.Artiste,
            lecture = m.Lecture,
            pochette = TypeImage(m.Pochette) is null ? null : Convert.ToHexString(SHA256.HashData(m.Pochette!), 0, 8),
        });

    public static void MapMedia(this WebApplication app)
    {
        app.MapGet("/api/media/pochette", async (IMedia media) =>
        {
            var image = (await media.Lire())?.Pochette;
            return TypeImage(image) is { } type ? Results.Bytes(image!, type) : Results.NotFound();
        });

        app.MapPost("/api/media/{commande}", async (string commande, IMedia media) =>
        {
            if (commande is not ("lecture" or "precedent" or "suivant"))
                return Results.NotFound();
            try
            {
                if (await media.Commander(commande))
                    return Results.NoContent();
                app.Logger.LogWarning("Spotify : « {Commande} » sans effet (fermé ou refusé).", commande);
            }
            catch (Exception e)
            {
                app.Logger.LogError("Spotify : « {Commande} » en échec : {Message}", commande, e.Message);
            }
            return Results.Problem("Échec : voir la console du PC.");
        });
    }
}
