using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Regis.Agent;

/// <summary>Micro par défaut du PC. Interface pour que les tests ne touchent jamais au vrai micro.</summary>
public interface IMicro
{
    /// <summary>État réel, relu à chaque appel ; null si aucun micro n'est disponible.</summary>
    bool? Coupe { get; }

    /// <summary>Coupe le micro, ou le réactive. Lève une erreur sans micro.</summary>
    void Basculer();
}

// shortcut: seul le « périphérique par défaut » est visé ; si Windows désigne un autre
// « périphérique de communication par défaut », ajouter Role.Communications.
public sealed class MicroWindows : IMicro
{
    public bool? Coupe
    {
        get
        {
            try
            {
                using var liste = new MMDeviceEnumerator();
                if (!liste.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
                    return null;
                using var micro = liste.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return micro.AudioEndpointVolume.Mute;
            }
            catch (COMException)
            {
                return null; // Micro débranché pendant la lecture, ou service audio arrêté.
            }
        }
    }

    public void Basculer()
    {
        using var liste = new MMDeviceEnumerator();
        using var micro = liste.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        var volume = micro.AudioEndpointVolume;
        volume.Mute = !volume.Mute;
    }
}
