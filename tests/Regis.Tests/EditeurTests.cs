using System.Net;
using Regis.Agent;

namespace Regis.Tests;

public sealed class EditeurTests : IDisposable
{
    private readonly string _dossier = Directory.CreateTempSubdirectory("regis-test-").FullName;

    public void Dispose() => Directory.Delete(_dossier, true);

    [Theory]
    [InlineData("127.0.0.1", "localhost", "jeton", true)]
    [InlineData("::1", "127.0.0.1", "jeton", true)]
    [InlineData("192.168.0.20", "localhost", "jeton", false)]
    [InlineData("127.0.0.1", "attaquant.example", "jeton", false)]
    [InlineData("127.0.0.1", "localhost", "faux", false)]
    [InlineData("127.0.0.1", "localhost", null, false)]
    [InlineData(null, "localhost", "jeton", false)]
    public void L_editeur_est_reserve_au_PC(string? adresse, string hote, string? recu, bool attendu) =>
        Assert.Equal(attendu, Editeur.Autorise(adresse is null ? null : IPAddress.Parse(adresse), hote, recu, "jeton"));

    [Fact]
    public void L_enregistrement_valide_puis_sauvegarde_l_ancien_fichier()
    {
        var boutons = new Boutons(_dossier);
        boutons.CreerExempleSiAbsent();

        Assert.Throws<InvalidDataException>(() => boutons.Enregistrer("""{ "boutons": [ { "id": "a", "libelle": "A" } ] }"""));
        Assert.Throws<InvalidDataException>(() => boutons.Enregistrer("""{ "boutons": [], "pagesParApplication": { "x": "ailleurs" } }"""));
        Assert.Equal(5, boutons.Lire().Count);

        boutons.Enregistrer("""{ "boutons": [ { "id": "a", "libelle": "Été", "cible": "notepad.exe" } ], "pagesParApplication": { "Spotify": "audio" } }""");

        Assert.Equal("Été", Assert.Single(boutons.Lire()).Libelle);
        Assert.Equal("audio", boutons.LireConfiguration().PagesParApplication["spotify"]);
        Assert.True(File.Exists(boutons.Chemin + ".bak"));

        boutons.Enregistrer("""{ "boutons": [] }""");

        Assert.Equal(Boutons.Exemple, File.ReadAllText(boutons.Chemin + ".origine"));
        Assert.Throws<InvalidDataException>(() => boutons.Enregistrer(
            """{ "boutons": [ { "id": "a", "libelle": "A", "cible": "a.exe", "icone": "Mon_Icone.png" } ] }"""));
    }

    [Fact]
    public void Le_menu_Demarrer_liste_les_raccourcis_une_seule_fois()
    {
        var sous = Directory.CreateDirectory(Path.Combine(_dossier, "sous")).FullName;
        File.WriteAllText(Path.Combine(_dossier, "Zed.lnk"), "");
        File.WriteAllText(Path.Combine(sous, "Alpha.lnk"), "");
        File.WriteAllText(Path.Combine(sous, "zed.lnk"), "");
        File.WriteAllText(Path.Combine(sous, "lisezmoi.txt"), "");

        Assert.Equal(["Alpha", "Zed"], Editeur.Applications(_dossier, "Z:/absent").Select(a => a.Nom));
    }
}
