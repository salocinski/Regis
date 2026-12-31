using Regis.Agent;

namespace Regis.Tests;

internal sealed class CapteursFactices : ICapteurs
{
    public Task<Mesures> Lire() => Task.FromResult(new Mesures(1, 2, 3, 4));
}

public sealed class CapteursTests
{
    [Fact]
    public void La_charge_processeur_se_calcule_entre_deux_releves()
    {
        Assert.Null(CapteursWindows.Charge((0, 0), (50, 100)));
        Assert.Equal(75, CapteursWindows.Charge((50, 100), (75, 200)));
        Assert.Null(CapteursWindows.Charge((50, 100), (50, 100)));
    }

    [Fact]
    public async Task Les_mesures_de_Windows_sont_lues()
    {
        var capteurs = new CapteursWindows();
        var premiere = capteurs.Lire();
        Assert.Same(premiere, capteurs.Lire()); // Demandes rapprochées : une seule mesure.
        await premiere;
        await Task.Delay(1100);
        var mesures = await capteurs.Lire();

        Assert.InRange(mesures.Cpu!.Value, 0, 100);
        Assert.InRange(mesures.Ram!.Value, 1, 100);
    }

    [Fact]
    public void La_temperature_du_processeur_vient_du_capteur_CPU_de_HWiNFO()
    {
        const string Cpu = "CPU [#0]: Intel Core i7-7700K: DTS";
        Assert.Equal(54, CapteursWindows.AnalyserHwinfo([(Cpu, "Températures à cœur", "54 °C", "54")]));
        Assert.Equal(53, CapteursWindows.AnalyserHwinfo([("GPU [#0]", "Température", "44 °C", "44"), (Cpu, "Core 0", "40 °C", "40"),
            (Cpu, "CPU Package", "52,6 °C", "52,6")]));
        Assert.Null(CapteursWindows.AnalyserHwinfo([(Cpu, "Distance au TjMAX", "46 °C", "46")]));
        Assert.Null(CapteursWindows.AnalyserHwinfo([(Cpu, "CPU Package Power", "30 W", "30")]));
        Assert.Null(CapteursWindows.AnalyserHwinfo([]));
    }

    [Theory]
    [InlineData("29, 44\r\n", 29, 44)]
    [InlineData("21, 45.84", 21, 46)]
    [InlineData("[N/A], 44", null, 44)]
    [InlineData("NVIDIA-SMI has failed", null, null)]
    [InlineData(null, null, null)]
    public void La_sortie_de_nvidia_smi_est_analysee(string? sortie, int? charge, int? temperature) =>
        Assert.Equal((charge, temperature), CapteursWindows.AnalyserGpu(sortie));
}
