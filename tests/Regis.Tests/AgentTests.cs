using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regis.Agent;

namespace Regis.Tests;

public sealed class AgentTests : IDisposable
{
    private const string Origine = "https://localhost";
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;
    private readonly List<string> _lances = [];
    private readonly WebApplicationFactory<Program> _fabrique;

    public AgentTests()
    {
        File.WriteAllText(Path.Combine(_dossier, "regis.json"), """
            { "boutons": [ { "id": "test", "libelle": "Test", "icone": "T", "cible": "programme-secret.exe" } ] }
            """);
        _fabrique = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("dossier", _dossier);
            // Aucune application réelle n'est lancée.
            b.ConfigureTestServices(s => s.AddSingleton<Action<Bouton>>(x => _lances.Add(x.Id)).AddSingleton<IMicro>(new MicroFactice())
                .AddSingleton<IMedia>(new MediaFactice()).AddSingleton<ICapteurs>(new CapteursFactices()).AddSingleton<ApplicationActive>(() => null));
        });
    }

    public void Dispose()
    {
        _fabrique.Dispose();
        Directory.Delete(_dossier, true);
    }

    private HttpClient Client(string? origine = Origine)
    {
        var client = _fabrique.CreateClient(new() { BaseAddress = new Uri(Origine) });
        if (origine is not null)
            client.DefaultRequestHeaders.Add("Origin", origine);
        return client;
    }

    private string OuvrirCode() => _fabrique.Services.GetRequiredService<Appairage>().OuvrirCode();

    private static Task<HttpResponseMessage> Appairer(HttpClient client, string code) =>
        client.PostAsJsonAsync("/api/appairage", new { code });

    private async Task<HttpClient> ClientAppaire()
    {
        var client = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await Appairer(client, OuvrirCode())).StatusCode);
        return client;
    }

    [Fact]
    public async Task Un_telephone_appaire_n_accede_pas_a_l_editeur()
    {
        var client = await ClientAppaire();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/editeur-api/config")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/editeur-api/config", new StringContent("{}"))).StatusCode);
    }

    [Fact]
    public async Task Une_image_de_bouton_est_servie_au_seul_telephone_appaire()
    {
        Directory.CreateDirectory(Path.Combine(_dossier, "icones"));
        File.WriteAllBytes(Path.Combine(_dossier, "icones", "a.png"), [0x89]);
        var client = await ClientAppaire();

        Assert.Equal("image/png", (await client.GetAsync("/api/icones/a.png")).Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/icones/..%5Cregis.json")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync("/api/icones/a.png")).StatusCode);
    }

    [Theory]
    [InlineData("/editeur-api/config", "localhost", true, 200)]
    [InlineData("/EDITEUR-API/config", "localhost", false, 403)]
    [InlineData("/editeur-api/config", "attaquant.example", true, 403)]
    public async Task L_editeur_repond_au_PC_avec_le_jeton(string chemin, string hote, bool avecJeton, int attendu)
    {
        var jeton = _fabrique.Services.GetRequiredService<JetonEditeur>().Valeur;

        var reponse = await _fabrique.Server.SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Loopback;
            c.Request.Scheme = "https";
            c.Request.Host = new(hote);
            c.Request.Path = chemin;
            c.Request.Method = "GET";
            if (avecJeton)
                c.Request.Headers["X-Regis-Editeur"] = jeton;
        });

        Assert.Equal(attendu, reponse.Response.StatusCode);
    }

    [Fact]
    public async Task Le_manifeste_est_servi_avec_son_type()
    {
        var reponse = await Client().GetAsync("/manifest.webmanifest");

        Assert.Equal("application/manifest+json", reponse.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("GET", "/api/boutons")]
    [InlineData("GET", "/api/capteurs")]
    [InlineData("GET", "/api/evenements")]
    [InlineData("POST", "/api/actions/test")]
    public async Task Un_appareil_non_appaire_est_refuse(string methode, string chemin)
    {
        await ClientAppaire();
        var intrus = Client();
        intrus.DefaultRequestHeaders.Add("Cookie", "__Host-regis=faux");

        var reponse = await intrus.SendAsync(new(new HttpMethod(methode), chemin));

        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        Assert.Empty(_lances);
    }

    [Fact]
    public async Task L_appairage_donne_un_cookie_protege_et_le_code_ne_sert_qu_une_fois()
    {
        var client = Client();
        var code = OuvrirCode();

        var reponse = await Appairer(client, code);

        var cookie = Assert.Single(reponse.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/actions/test", null)).StatusCode);
        Assert.Equal(["test"], _lances);
        Assert.Equal(HttpStatusCode.Forbidden, (await Appairer(Client(), code)).StatusCode);
    }

    [Fact]
    public async Task Cinq_mauvais_codes_ferment_l_appairage()
    {
        var client = Client();
        var code = OuvrirCode();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Forbidden, (await Appairer(client, "faux")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Appairer(client, code)).StatusCode);
    }

    [Fact]
    public void Un_code_expire_est_refuse()
    {
        var horloge = new Horloge();
        var appairage = new Appairage(_dossier, horloge);
        var code = appairage.OuvrirCode();
        horloge.Maintenant += TimeSpan.FromMinutes(6);

        Assert.Null(appairage.Appairer(code));
    }

    [Fact]
    public async Task Un_nouvel_appairage_revoque_le_precedent()
    {
        var ancien = await ClientAppaire();
        await ClientAppaire();

        Assert.Equal(HttpStatusCode.Unauthorized, (await ancien.GetAsync("/api/boutons")).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://attaquant.example")]
    public async Task Une_autre_origine_ne_peut_pas_agir(string? origine)
    {
        var client = await ClientAppaire();
        client.DefaultRequestHeaders.Remove("Origin");
        if (origine is not null)
            client.DefaultRequestHeaders.Add("Origin", origine);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/actions/test", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Appairer(client, OuvrirCode())).StatusCode);
        Assert.Empty(_lances);
    }

    [Theory]
    [InlineData("inconnue")]
    [InlineData("programme-secret.exe")]
    [InlineData("https%3A%2F%2Fexample.org")]
    public async Task Une_action_inconnue_est_rejetee(string id)
    {
        var client = await ClientAppaire();

        var reponse = await client.PostAsync("/api/actions/" + id, null);

        Assert.Equal(HttpStatusCode.NotFound, reponse.StatusCode);
        Assert.Empty(_lances);
    }

    [Fact]
    public async Task La_liste_des_boutons_ne_revele_pas_les_cibles()
    {
        var client = await ClientAppaire();

        var json = await client.GetStringAsync("/api/boutons");

        Assert.Contains("\"libelle\":\"Test\"", json);
        Assert.DoesNotContain("programme-secret", json);
    }

    [Fact]
    public async Task Le_canal_en_direct_signale_les_boutons()
    {
        var client = await ClientAppaire();
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        using var reponse = await client.GetAsync("/api/evenements", HttpCompletionOption.ResponseHeadersRead, delai.Token);
        using var flux = new StreamReader(await reponse.Content.ReadAsStreamAsync(delai.Token));

        Assert.Equal("text/event-stream", reponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal("event: boutons", await flux.ReadLineAsync(delai.Token));
    }

    [Fact]
    public async Task La_page_est_servie()
    {
        Assert.Contains("app.js", await Client().GetStringAsync("/"));
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("{}")]
    [InlineData("""{ "boutons": [ null ] }""")]
    [InlineData("""{ "boutons": [ { "id": "a", "libelle": "A" } ] }""")]
    [InlineData("""{ "boutons": [ { "id": "a", "libelle": "A", "cible": "ms-settings:display" } ] }""")]
    [InlineData("""{ "boutons": [ { "id": "a", "libelle": "A", "cible": "x" }, { "id": "a", "libelle": "B", "cible": "y" } ] }""")]
    public void Une_configuration_invalide_est_refusee(string contenu)
    {
        var boutons = new Boutons(_dossier);
        File.WriteAllText(boutons.Chemin, contenu);

        Assert.Throws<InvalidDataException>(() => boutons.Lire());
    }

    [Fact]
    public void L_exemple_et_les_cibles_prevues_sont_lus()
    {
        var boutons = new Boutons(_dossier);
        File.WriteAllText(boutons.Chemin, Boutons.Exemple);
        Assert.Equal(5, boutons.Lire().Count);

        File.WriteAllText(boutons.Chemin, """{ "boutons": [ { "id": "f", "libelle": "F", "cible": "C:/dossier/fichier.txt" }, ] }""");
        Assert.Equal("C:/dossier/fichier.txt", Assert.Single(boutons.Lire()).Cible);
    }

    [Fact]
    public void Un_fichier_avec_espaces_et_variable_d_environnement_est_prepare()
    {
        // Variable propre au test, pour ne dépendre d'aucun chemin de la machine.
        Environment.SetEnvironmentVariable("REGIS_TEST", _dossier);
        var info = Boutons.Preparer(new("f", "F", "%REGIS_TEST%/Mes notes/liste du jour.txt", Arguments: "--a \"b c\""));

        Assert.Equal(_dossier + "/Mes notes/liste du jour.txt", info.FileName);
        Assert.Equal(Path.Combine(_dossier, "Mes notes"), info.WorkingDirectory);
        Assert.Equal("--a \"b c\"", info.Arguments);
        Assert.True(info.UseShellExecute);
    }

    [Theory]
    [InlineData("https://example.org/page?q=a%20b")]
    [InlineData("notepad.exe")]
    public void Un_site_ou_un_programme_du_path_est_prepare_tel_quel(string cible)
    {
        var info = Boutons.Preparer(new("s", "S", cible));

        Assert.Equal(cible, info.FileName);
        Assert.Equal("", info.WorkingDirectory);
        Assert.Equal("", info.Arguments);
        Assert.True(info.UseShellExecute);
    }

    [Fact]
    public void Une_cible_introuvable_leve_une_erreur()
    {
        // Le fichier n'existe pas : rien ne démarre.
        var cible = Path.Combine(_dossier, "absent", "rien.exe");

        Assert.Throws<Win32Exception>(() => Boutons.Lancer(new("x", "X", cible)));
    }

    [Fact]
    public async Task Un_lancement_en_echec_ne_revele_pas_la_cible()
    {
        using var fabrique = _fabrique.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<Action<Bouton>>(x => throw new InvalidOperationException(x.Cible))));
        var client = fabrique.CreateClient(new() { BaseAddress = new Uri(Origine) });
        client.DefaultRequestHeaders.Add("Origin", Origine);
        var code = fabrique.Services.GetRequiredService<Appairage>().OuvrirCode();
        await Appairer(client, code);

        var reponse = await client.PostAsync("/api/actions/test", null);

        Assert.Equal(HttpStatusCode.InternalServerError, reponse.StatusCode);
        Assert.DoesNotContain("programme-secret", await reponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Le_certificat_serveur_est_signe_par_l_autorite_et_couvre_l_adresse()
    {
        var adresse = IPAddress.Parse("192.0.2.10"); // plage réservée à la documentation
        using var serveur = Certificats.ChargerOuCreer(_dossier, [adresse]);
        using var autorite = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(_dossier, "regis-ca.crt"));
        using var chaine = new X509Chain();
        // Confiance limitée à ce test : le magasin Windows n'est pas modifié.
        chaine.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chaine.ChainPolicy.CustomTrustStore.Add(autorite);
        chaine.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

        Assert.True(chaine.Build(serveur));
        Assert.True(serveur.HasPrivateKey);
        Assert.False(autorite.HasPrivateKey);
        Assert.True(Certificats.Couvre(serveur, adresse));
        Assert.False(Certificats.Couvre(serveur, IPAddress.Parse("192.0.2.11")));
    }

    private sealed class Horloge : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }
}
