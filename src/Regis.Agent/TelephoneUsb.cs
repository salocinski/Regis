using System.Diagnostics;

namespace Regis.Agent;

/// <summary>Ouvre la page de Regis sur un téléphone Android au moment où il est branché en USB (adb).</summary>
public static class TelephoneUsb
{
    /// <summary>Numéros de série autorisés et branchés en USB, d'après « adb devices ».</summary>
    public static HashSet<string> Analyser(string sortie) =>
        sortie.Split('\n')
            .Select(ligne => ligne.Trim().Split('\t'))
            // Ni les appareils en réseau (adresse:port), ni les émulateurs.
            .Where(c => c is [var serie, "device"] && !serie.Contains(':') && !serie.StartsWith("emulator-", StringComparison.Ordinal))
            .Select(c => c[0])
            .ToHashSet();

    public static async Task Surveiller(string adb, string url, ILogger journal, CancellationToken arret)
    {
        try
        {
            // Sans redirection : le service adb reste ouvert et garderait le canal de sortie.
            await Executer(adb, false, arret, "start-server");
            HashSet<string>? avant = null;
            while (true)
            {
                var sortie = await Executer(adb, true, arret, "devices");
                if (sortie is not null)
                {
                    var presents = Analyser(sortie);
                    // Au premier relevé, rien : seul un branchement ouvre la page, pas un redémarrage de l'agent.
                    foreach (var serie in avant is null ? [] : presents.Except(avant))
                    {
                        await Executer(adb, true, arret, "-s", serie, "shell", "am", "start", "-a", "android.intent.action.VIEW", "-d", url);
                        journal.LogWarning("Téléphone branché : page ouverte.");
                    }
                    avant = presents;
                }
                await Task.Delay(TimeSpan.FromSeconds(2), arret);
            }
        }
        catch (OperationCanceledException)
        {
            // Arrêt de l'agent.
        }
        catch (Exception e)
        {
            journal.LogError("Surveillance USB arrêtée : {Message}", e.Message);
        }
    }

    private static async Task<string?> Executer(string adb, bool lire, CancellationToken arret, params string[] arguments)
    {
        var demarrage = new ProcessStartInfo(adb, arguments) { RedirectStandardOutput = lire, CreateNoWindow = lire };
        using var processus = Process.Start(demarrage)!;
        using var delai = CancellationTokenSource.CreateLinkedTokenSource(arret);
        delai.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var sortie = lire ? await processus.StandardOutput.ReadToEndAsync(delai.Token) : "";
            await processus.WaitForExitAsync(delai.Token);
            return processus.ExitCode == 0 ? sortie : null;
        }
        catch (OperationCanceledException) when (!arret.IsCancellationRequested)
        {
            processus.Kill();
            return null;
        }
    }
}
