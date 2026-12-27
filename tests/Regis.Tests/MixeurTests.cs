using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regis.Agent;

namespace Regis.Tests;

public sealed class MixeurTests : IDisposable
{
    private const string Origine = "https://localhost";
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;
    private readonly FauxAudio _audio = new();
    private readonly WebApplicationFactory<Program> _fabrique;

    public MixeurTests()
    {
        // Appareil déjà appairé : au démarrage, l'agent n'ouvre pas de code qui remplacerait celui du test.
        File.WriteAllText(Path.Combine(_dossier, "appareil.txt"), "");
        _fabrique = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("dossier", _dossier);
            // Le vrai volume n'est jamais touché.
            b.ConfigureTestServices(s => s.AddSingleton<IAudio>(_audio));
        });
    }

    public void Dispose()
    {
        _fabrique.Dispose();
        Directory.Delete(_dossier, true);
    }

    private HttpClient Client()
    {
        var client = _fabrique.CreateClient(new() { BaseAddress = new Uri(Origine) });
        client.DefaultRequestHeaders.Add("Origin", Origine);
        return client;
    }

    private async Task<HttpClient> ClientAppaire()
    {
        var client = Client();
        var code = _fabrique.Services.GetRequiredService<Appairage>().OuvrirCode();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/appairage", new { code })).StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> Envoyer(HttpClient client, string chemin, string corps) =>
        client.PostAsync(chemin, new StringContent(corps, Encoding.UTF8, "application/json"));

    [Theory]
    [InlineData("GET", "/api/mixeur")]
    [InlineData("POST", "/api/mixeur/general")]
    [InlineData("POST", "/api/mixeur/applications/lecteur")]
    public async Task Un_appareil_non_appaire_est_refuse(string methode, string chemin)
    {
        var reponse = await Client().SendAsync(new(new HttpMethod(methode), chemin) { Content = JsonContent.Create(new { volume = 10 }) });

        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        Assert.Empty(_audio.Reglages);
    }

    [Fact]
    public async Task Une_autre_origine_ne_peut_pas_regler()
    {
        var client = await ClientAppaire();
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://attaquant.example");

        var reponse = await Envoyer(client, "/api/mixeur/general", """{ "volume": 10 }""");

        Assert.Equal(HttpStatusCode.Forbidden, reponse.StatusCode);
        Assert.Empty(_audio.Reglages);
    }

    [Fact]
    public async Task Le_mixeur_liste_le_volume_general_et_les_applications()
    {
        var client = await ClientAppaire();

        var etat = await client.GetFromJsonAsync<EtatMixeur>("/api/mixeur");

        Assert.Equal(40, etat!.General);
        Assert.Equal(new VolumeApplication("lecteur", "Mon <lecteur>", 80), Assert.Single(etat.Applications));
    }

    [Fact]
    public async Task Le_volume_general_et_celui_d_une_application_se_reglent()
    {
        var client = await ClientAppaire();

        Assert.Equal(HttpStatusCode.NoContent, (await Envoyer(client, "/api/mixeur/general", """{ "volume": 0 }""")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Envoyer(client, "/api/mixeur/applications/lecteur", """{ "volume": 100 }""")).StatusCode);

        Assert.Equal([(null, 0), ("lecteur", 100)], _audio.Reglages);
    }

    [Theory]
    [InlineData("""{ "volume": -1 }""")]
    [InlineData("""{ "volume": 101 }""")]
    [InlineData("""{ "volume": 1.5 }""")]
    [InlineData("""{ "volume": "fort" }""")]
    [InlineData("""{ "volume": null }""")]
    [InlineData("{}")]
    [InlineData("pas du json")]
    public async Task Un_volume_invalide_est_refuse(string corps)
    {
        var client = await ClientAppaire();

        foreach (var chemin in new[] { "/api/mixeur/general", "/api/mixeur/applications/lecteur" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Envoyer(client, chemin, corps)).StatusCode);

        Assert.Empty(_audio.Reglages);
    }

    [Fact]
    public async Task Une_application_inconnue_est_rejetee()
    {
        var client = await ClientAppaire();

        var reponse = await Envoyer(client, "/api/mixeur/applications/inconnue", """{ "volume": 10 }""");

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
        Assert.Empty(_audio.Reglages);
    }

    [Fact]
    public async Task Un_echec_audio_ne_revele_pas_le_detail()
    {
        var client = await ClientAppaire();
        _audio.Panne = "detail-interne";

        var reponse = await client.GetAsync("/api/mixeur");

        Assert.Equal(HttpStatusCode.InternalServerError, reponse.StatusCode);
        Assert.DoesNotContain("detail-interne", await reponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Sans_peripherique_le_mixeur_est_vide()
    {
        var audio = new AudioWindows(() => throw new COMException("aucun périphérique"));

        var etat = audio.Lire();

        Assert.Null(etat.General);
        Assert.Empty(etat.Applications);
        Assert.False(audio.Regler(null, 10));
        Assert.False(audio.Regler("lecteur", 10));
    }

    [Fact]
    public async Task La_page_charge_le_mixeur()
    {
        var client = Client();

        Assert.Contains("mixeur.js", await client.GetStringAsync("/"));
        Assert.Contains("/api/mixeur", await client.GetStringAsync("/mixeur.js"));
    }

    private sealed class FauxAudio : IAudio
    {
        public List<(string?, int)> Reglages { get; } = [];
        public string? Panne { get; set; }

        public EtatMixeur Lire() => Panne is null
            ? new(40, [new("lecteur", "Mon <lecteur>", 80)])
            : throw new InvalidOperationException(Panne);

        public bool Regler(string? application, int volume)
        {
            if (application is not (null or "lecteur"))
                return false;
            Reglages.Add((application, volume));
            return true;
        }
    }
}
