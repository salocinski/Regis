using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regis.Agent;
using static Regis.Agent.Clavier;

namespace Regis.Tests;

public sealed class ClavierTests : IDisposable
{
    private const string Origine = "https://localhost";
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;
    private readonly List<Frappe[]> _envois = [];
    private readonly List<string> _lances = [];
    private int? _acceptees;
    private readonly WebApplicationFactory<Program> _fabrique;

    public ClavierTests()
    {
        File.WriteAllText(Path.Combine(_dossier, "regis.json"), """
            { "boutons": [ { "id": "c", "libelle": "Capture", "touches": "Win+Maj+S" } ] }
            """);
        _fabrique = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("dossier", _dossier);
            // Aucune frappe réelle : l'envoi est enregistré.
            b.ConfigureTestServices(s => s
                .AddSingleton<Envoi>(Enregistrer)
                .AddSingleton<Action<Bouton>>(x => _lances.Add(x.Id))
                .AddSingleton<IMicro>(new MicroFactice()));
        });
    }

    public void Dispose()
    {
        _fabrique.Dispose();
        Directory.Delete(_dossier, true);
    }

    private int Enregistrer(Frappe[] frappes)
    {
        _envois.Add(frappes);
        return _acceptees ?? frappes.Length;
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
    public async Task Le_bouton_envoie_le_raccourci_sans_le_reveler_au_telephone()
    {
        var client = await ClientAppaire();

        Assert.DoesNotContain("Maj", await client.GetStringAsync("/api/boutons"));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/actions/c", null)).StatusCode);
        Assert.Equal(
            [new(0x5B, false), new(0x10, false), new('S', false), new('S', true), new(0x10, true), new(0x5B, true)],
            Assert.Single(_envois));
        Assert.Empty(_lances);
    }

    [Fact]
    public async Task Un_envoi_refuse_par_Windows_remonte_au_telephone()
    {
        _acceptees = 0;
        var client = await ClientAppaire();

        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsync("/api/actions/c", null)).StatusCode);
        Assert.Single(_envois);
    }

    [Theory]
    [InlineData(1, new[] { 0x11 })]
    [InlineData(2, new[] { 0x12, 0x11 })]
    [InlineData(3, new[] { 0x4D, 0x12, 0x11 })]
    [InlineData(4, new[] { 0x12, 0x11 })]
    [InlineData(5, new[] { 0x11 })]
    public void Un_envoi_partiel_relache_les_touches_restees_enfoncees(int acceptees, int[] relachees)
    {
        _acceptees = acceptees;

        Assert.Throws<InvalidOperationException>(() => Envoyer(Enregistrer, "Ctrl+Alt+M"));

        Assert.Equal(2, _envois.Count);
        Assert.Equal(relachees.Select(t => new Frappe((ushort)t, true)), _envois[1]);
    }

    [Theory]
    [InlineData("Win+ImprEcran", new[] { 0x5B, 0x2C })]
    [InlineData("ctrl + alt + m", new[] { 0x11, 0x12, 0x4D })]
    [InlineData("F24", new[] { 0x87 })]
    [InlineData("Ctrl+0", new[] { 0x11, 0x30 })]
    public void Les_touches_sont_reconnues(string raccourci, int[] codes) =>
        Assert.Equal(codes.Select(c => (ushort)c), Analyser(raccourci));

    [Theory]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "Ctrl+" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "Ctrl+Truc" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "F25" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "Ctrl+Ctrl" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": 1 }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "F24", "cible": "x" }""")]
    [InlineData("""{ "id": "a", "libelle": "A", "touches": "F24", "action": "micro" }""")]
    public void Un_raccourci_invalide_est_refuse(string bouton)
    {
        var boutons = new Boutons(_dossier);
        File.WriteAllText(boutons.Chemin, $$"""{ "boutons": [ {{bouton}} ] }""");

        Assert.Throws<InvalidDataException>(() => boutons.Lire());
    }

    [Fact]
    public void L_exemple_est_valide_et_propose_la_capture()
    {
        var boutons = new Boutons(_dossier);
        File.WriteAllText(boutons.Chemin, Boutons.Exemple);

        Assert.Contains(boutons.Lire(), b => b.Touches == "Win+Maj+S");
    }

    [Fact]
    public void La_structure_envoyee_a_Windows_est_conforme()
    {
        Assert.Equal(nint.Size == 8 ? 40 : 28, Marshal.SizeOf<Entree>());
        var entree = Preparer(new(0x5B, true));
        Assert.Equal((1u, (ushort)0x5B, 3u), (entree.Type, entree.Donnees.Clavier.Touche, entree.Donnees.Clavier.Drapeaux));
        Assert.Equal(0u, Preparer(new('S', false)).Donnees.Clavier.Drapeaux);
    }
}
