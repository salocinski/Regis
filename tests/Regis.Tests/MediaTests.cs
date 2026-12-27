using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regis.Agent;

namespace Regis.Tests;

public sealed class MediaFactice : IMedia
{
    public Morceau? Morceau { get; set; }
    public List<string> Commandes { get; } = [];

    public Task<Morceau?> Lire() => Task.FromResult(Morceau);

    public Task<bool> Commander(string commande)
    {
        if (Morceau is null)
            return Task.FromResult(false);
        Commandes.Add(commande);
        return Task.FromResult(true);
    }
}

public sealed class MediaTests : IDisposable
{
    private const string Origine = "https://localhost";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2];
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;
    private readonly MediaFactice _media = new() { Morceau = new("Titre", "Artiste", true, Jpeg) };
    private readonly WebApplicationFactory<Program> _fabrique;

    public MediaTests()
    {
        _fabrique = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("dossier", _dossier);
            b.ConfigureTestServices(s => s.AddSingleton<IMedia>(_media).AddSingleton<IMicro>(new MicroFactice()));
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
        await client.PostAsJsonAsync("/api/appairage", new { code });
        return client;
    }

    [Theory]
    [InlineData("lecture")]
    [InlineData("precedent")]
    [InlineData("suivant")]
    public async Task Une_commande_connue_est_transmise(string commande)
    {
        var client = await ClientAppaire();

        var reponse = await client.PostAsync("/api/media/" + commande, null);

        Assert.Equal(HttpStatusCode.NoContent, reponse.StatusCode);
        Assert.Equal([commande], _media.Commandes);
    }

    [Fact]
    public async Task Une_commande_inconnue_ou_non_autorisee_est_refusee()
    {
        var client = await ClientAppaire();
        var intrus = Client();

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/media/stop", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/media/Lecture", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await intrus.PostAsync("/api/media/lecture", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await intrus.GetAsync("/api/media/pochette")).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/media/lecture", null)).StatusCode);
        Assert.Empty(_media.Commandes);
    }

    [Fact]
    public async Task La_pochette_est_servie_avec_le_type_de_son_contenu()
    {
        var client = await ClientAppaire();

        var reponse = await client.GetAsync("/api/media/pochette");

        Assert.Equal("image/jpeg", reponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Jpeg, await reponse.Content.ReadAsByteArrayAsync());

        _media.Morceau = new("T", "A", true, [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Assert.Equal("image/png", (await client.GetAsync("/api/media/pochette")).Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Une_pochette_qui_n_est_pas_une_image_ou_trop_grosse_est_ecartee()
    {
        var client = await ClientAppaire();
        var enorme = new byte[RoutesMedia.TailleMaxPochette + 1];
        Jpeg.CopyTo(enorme, 0);

        foreach (var image in new[] { "<svg onload=alert(1)>"u8.ToArray(), enorme, [], null })
        {
            _media.Morceau = new("T", "A", false, image);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/media/pochette")).StatusCode);
            Assert.Contains("\"pochette\":null", await RoutesMedia.Etat(_media));
        }
    }

    [Fact]
    public async Task Sans_Spotify_l_agent_repond_proprement()
    {
        _media.Morceau = null;
        var client = await ClientAppaire();

        Assert.Equal("null", await RoutesMedia.Etat(_media));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/media/pochette")).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsync("/api/media/lecture", null)).StatusCode);
    }

    [Fact]
    public async Task Le_canal_en_direct_suit_le_morceau()
    {
        var client = await ClientAppaire();
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var reponse = await client.GetAsync("/api/evenements", HttpCompletionOption.ResponseHeadersRead, delai.Token);
        using var flux = new StreamReader(await reponse.Content.ReadAsStreamAsync(delai.Token));

        async Task<string> EtatSuivant()
        {
            while (await flux.ReadLineAsync(delai.Token) != "event: media") { }
            return (await flux.ReadLineAsync(delai.Token))!;
        }

        Assert.Contains("\"artiste\":\"Artiste\",\"lecture\":true", await EtatSuivant());
        _media.Morceau = _media.Morceau! with { Lecture = false };
        Assert.Contains("\"lecture\":false", await EtatSuivant());
        _media.Morceau = null;
        Assert.Equal("data: null", await EtatSuivant());
    }
}
