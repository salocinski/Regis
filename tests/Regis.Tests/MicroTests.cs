using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regis.Agent;

namespace Regis.Tests;

/// <summary>Remplace le vrai micro dans les tests.</summary>
public sealed class MicroFactice : IMicro
{
    public bool? Coupe { get; set; } = false;

    public void Basculer() => Coupe = !(Coupe ?? throw new InvalidOperationException("Aucun micro."));
}

public sealed class MicroTests : IDisposable
{
    private const string Origine = "https://localhost";
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;
    private readonly MicroFactice _micro = new();
    private readonly List<string> _lances = [];
    private readonly WebApplicationFactory<Program> _fabrique;

    public MicroTests()
    {
        File.WriteAllText(Path.Combine(_dossier, "regis.json"), """
            { "boutons": [ { "id": "m", "libelle": "Micro", "action": "micro" } ] }
            """);
        _fabrique = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("dossier", _dossier);
            b.ConfigureTestServices(s => s.AddSingleton<IMicro>(_micro).AddSingleton<Action<Bouton>>(x => _lances.Add(x.Id))
                .AddSingleton<IMedia>(new MediaFactice()));
        });
    }

    public void Dispose()
    {
        _fabrique.Dispose();
        Directory.Delete(_dossier, true);
    }

    private async Task<HttpClient> ClientAppaire()
    {
        var client = _fabrique.CreateClient(new() { BaseAddress = new Uri(Origine) });
        client.DefaultRequestHeaders.Add("Origin", Origine);
        var code = _fabrique.Services.GetRequiredService<Appairage>().OuvrirCode();
        await client.PostAsJsonAsync("/api/appairage", new { code });
        return client;
    }

    [Fact]
    public async Task Le_bouton_coupe_puis_reactive_le_micro_sans_rien_lancer()
    {
        var client = await ClientAppaire();

        Assert.Contains("\"action\":\"micro\"", await client.GetStringAsync("/api/boutons"));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/actions/m", null)).StatusCode);
        Assert.True(_micro.Coupe);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/actions/m", null)).StatusCode);
        Assert.False(_micro.Coupe);
        Assert.Empty(_lances);
    }

    [Fact]
    public async Task Sans_micro_l_agent_repond_proprement()
    {
        _micro.Coupe = null;
        var client = await ClientAppaire();

        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsync("/api/actions/m", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/boutons")).StatusCode);
    }

    [Fact]
    public async Task Le_canal_en_direct_suit_l_etat_reel_du_micro()
    {
        var client = await ClientAppaire();
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var reponse = await client.GetAsync("/api/evenements", HttpCompletionOption.ResponseHeadersRead, delai.Token);
        using var flux = new StreamReader(await reponse.Content.ReadAsStreamAsync(delai.Token));

        async Task<string> EtatSuivant()
        {
            while (await flux.ReadLineAsync(delai.Token) != "event: micro") { }
            return (await flux.ReadLineAsync(delai.Token))!;
        }

        Assert.Equal("data: actif", await EtatSuivant());
        // Changements faits hors de Regis, comme depuis Windows.
        _micro.Coupe = true;
        Assert.Equal("data: coupe", await EtatSuivant());
        _micro.Coupe = null;
        Assert.Equal("data: absent", await EtatSuivant());
    }

    [Theory]
    [InlineData("""{ "id": "a", "libelle": "A", "action": "son" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "action": "Micro" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "action": "" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "action": 1 }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "action": "micro", "cible": "x" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "cible": " " }""")]
    public void Un_bouton_d_action_invalide_est_refuse(string bouton)
    {
        var boutons = new Boutons(_dossier);
        File.WriteAllText(boutons.Chemin, $$"""{ "boutons": [ {{bouton}} ] }""");

        Assert.Throws<InvalidDataException>(() => boutons.Lire());
    }
}
