using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Regis.Agent;

/// <summary>Mesures du PC ; null quand une valeur n'est pas disponible.</summary>
public sealed record Mesures(int? Cpu, int? Ram, int? Gpu, int? TemperatureGpu, int? TemperatureCpu = null);

/// <summary>Interface pour que les tests ne dépendent pas du matériel.</summary>
public interface ICapteurs
{
    Task<Mesures> Lire();
}

// shortcut: température CPU seulement si HWiNFO la publie (Regis reste sans droits administrateur), et GPU NVIDIA
// seulement ; ajouter une autre source au besoin.
public sealed class CapteursWindows : ICapteurs
{
    private readonly Lock _verrou = new();
    private (long Inactif, long Total) _avant;

    private Task<Mesures>? _derniere;
    private long _quand;

    // Une mesure par seconde au plus, partagée : des requêtes en boucle ne multiplient pas les nvidia-smi.
    public Task<Mesures> Lire()
    {
        lock (_verrou)
        {
            if (_derniere is null || (_derniere.IsCompleted && Environment.TickCount64 - _quand >= 1000))
                (_derniere, _quand) = (Mesurer(), Environment.TickCount64);
            return _derniere;
        }
    }

    private async Task<Mesures> Mesurer()
    {
        var (gpu, temperature) = AnalyserGpu(await InterrogerGpu());
        return new(Cpu(), Ram(), gpu, temperature, TemperatureCpu());
    }

    /// <summary>Capteurs publiés par le « Gadget » de HWiNFO : capteur, libellé, valeur affichée, valeur brute.</summary>
    public static int? AnalyserHwinfo(IEnumerable<(string? Capteur, string? Libelle, string? Valeur, string? Brute)> capteurs)
    {
        // Le libellé suit la langue de HWiNFO (« Températures à cœur ») ; le nom du capteur commence par « CPU ».
        var choisi = capteurs
            .Where(c => c.Capteur?.StartsWith("CPU", StringComparison.OrdinalIgnoreCase) == true && c.Valeur?.Contains("°C") == true
                // « Distance au TjMAX » est une marge, pas une température.
                && c.Libelle?.Contains("TjMAX", StringComparison.OrdinalIgnoreCase) != true)
            .OrderByDescending(c => c.Libelle?.StartsWith("CPU Package", StringComparison.OrdinalIgnoreCase) == true)
            .FirstOrDefault();
        return double.TryParse(choisi.Brute?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var degres)
            && degres is > 0 and < 150
            ? (int)Math.Round(degres)
            : null;
    }

    private static int? TemperatureCpu()
    {
        // HWiNFO fermé : ses dernières valeurs peuvent rester dans le registre, ne pas les montrer.
        var processus = Process.GetProcessesByName("HWiNFO64");
        foreach (var p in processus)
            p.Dispose();
        if (processus.Length == 0)
            return null;
        using var cle = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\HWiNFO64\VSB");
        return cle is null ? null : AnalyserHwinfo(cle.GetValueNames()
            .Where(n => n.StartsWith("Label", StringComparison.Ordinal))
            .Select(n => n["Label".Length..])
            .Select(i => (cle.GetValue("Sensor" + i) as string, cle.GetValue("Label" + i) as string, cle.GetValue("Value" + i) as string, cle.GetValue("ValueRaw" + i) as string)));
    }

    /// <summary>Charge entre deux relevés ; null au premier.</summary>
    public static int? Charge((long Inactif, long Total) avant, (long Inactif, long Total) apres)
    {
        var total = apres.Total - avant.Total;
        return avant.Total == 0 || total <= 0
            ? null
            : (int)Math.Clamp(100 - 100 * (apres.Inactif - avant.Inactif) / total, 0, 100);
    }

    /// <summary>Première ligne « utilisation, température » de nvidia-smi.</summary>
    public static (int? Charge, int? Temperature) AnalyserGpu(string? sortie)
    {
        var champs = sortie?.Split('\n')[0].Split(',');
        // La température peut être décimale (« 45.84 »).
        static int? Nombre(string texte) =>
            double.TryParse(texte.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
                ? (int)Math.Round(n)
                : null;
        return champs is [var charge, var temperature] ? (Nombre(charge), Nombre(temperature)) : (null, null);
    }

    private int? Cpu()
    {
        if (!GetSystemTimes(out var inactif, out var noyau, out var utilisateur))
            return null;
        lock (_verrou)
        {
            var apres = (inactif, noyau + utilisateur); // Le temps noyau inclut l'inactivité.
            var charge = Charge(_avant, apres);
            _avant = apres;
            return charge;
        }
    }

    private static int? Ram()
    {
        var etat = new EtatMemoire { Taille = (uint)Marshal.SizeOf<EtatMemoire>() };
        return GlobalMemoryStatusEx(ref etat) ? (int)etat.Charge : null;
    }

    private static async Task<string?> InterrogerGpu()
    {
        // Chemin complet : jamais un nvidia-smi trouvé ailleurs.
        var demarrage = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            "--query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits")
        {
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        try
        {
            using var processus = Process.Start(demarrage)!;
            try
            {
                return await processus.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
                processus.Kill();
                return null;
            }
        }
        catch (Exception)
        {
            return null; // Pas de GPU NVIDIA.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EtatMemoire
    {
        public uint Taille, Charge;
        public ulong Total, Libre, TotalPage, LibrePage, TotalVirtuel, LibreVirtuel, Etendu;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long inactif, out long noyau, out long utilisateur);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref EtatMemoire etat);
}
