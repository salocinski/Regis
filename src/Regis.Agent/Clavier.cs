using System.Runtime.InteropServices;

namespace Regis.Agent;

/// <summary>Raccourcis clavier envoyés au PC (SendInput).</summary>
public static class Clavier
{
    public readonly record struct Frappe(ushort Touche, bool Relache);

    /// <summary>Injecte les frappes et rend le nombre accepté par Windows. Remplacé dans les tests : ils n'envoient rien.</summary>
    public delegate int Envoi(Frappe[] frappes);

    private static readonly Dictionary<string, ushort> Touches = Noms();

    private static Dictionary<string, ushort> Noms()
    {
        var noms = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ctrl"] = 0x11, ["Alt"] = 0x12, ["Maj"] = 0x10, ["Win"] = 0x5B,
            ["ImprEcran"] = 0x2C, ["Echap"] = 0x1B, ["Tab"] = 0x09, ["Entree"] = 0x0D, ["Espace"] = 0x20,
            ["Retour"] = 0x08, ["Suppr"] = 0x2E, ["Inser"] = 0x2D, ["Origine"] = 0x24, ["Fin"] = 0x23,
            ["PagePrec"] = 0x21, ["PageSuiv"] = 0x22,
            ["Gauche"] = 0x25, ["Haut"] = 0x26, ["Droite"] = 0x27, ["Bas"] = 0x28,
        };
        // Les codes virtuels des lettres et des chiffres sont leurs codes ASCII.
        foreach (var c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789")
            noms.Add(c.ToString(), c);
        for (var i = 1; i <= 24; i++)
            noms.Add($"F{i}", (ushort)(0x70 + i - 1));
        return noms;
    }

    /// <summary>« Win+Maj+S » vers les codes virtuels, dans l'ordre d'appui.</summary>
    /// <exception cref="InvalidDataException">Touche inconnue ou répétée.</exception>
    public static ushort[] Analyser(string raccourci)
    {
        var codes = raccourci.Split('+', StringSplitOptions.TrimEntries)
            .Select(nom => Touches.TryGetValue(nom, out var code)
                ? code
                : throw new InvalidDataException($"touche inconnue « {nom} » dans « {raccourci} »."))
            .ToArray();
        return codes.Distinct().Count() == codes.Length
            ? codes
            : throw new InvalidDataException($"touche répétée dans « {raccourci} ».");
    }

    /// <summary>Appuie dans l'ordre et relâche en sens inverse, en un seul envoi.</summary>
    // shortcut: aucun délai entre les touches ; si une application en manque, les espacer.
    public static void Envoyer(Envoi envoi, string raccourci)
    {
        var codes = Analyser(raccourci);
        Frappe[] frappes = [.. codes.Select(c => new Frappe(c, false)), .. codes.Reverse().Select(c => new Frappe(c, true))];
        var acceptees = envoi(frappes);
        if (acceptees == frappes.Length)
            return;

        // Envoi partiel : relâcher ce qui est resté enfoncé.
        var enfoncees = Math.Min(acceptees, frappes.Length - acceptees);
        if (enfoncees > 0)
            envoi([.. codes.Take(enfoncees).Reverse().Select(c => new Frappe(c, true))]);
        throw new InvalidOperationException($"Windows a refusé le raccourci « {raccourci} » (bureau verrouillé ?).");
    }

    public static int EnvoyerWindows(Frappe[] frappes)
    {
        var entrees = frappes.Select(Preparer).ToArray();
        return (int)SendInput((uint)entrees.Length, entrees, Marshal.SizeOf<Entree>());
    }

    /// <summary>Séparé de l'envoi pour être testé sans rien frapper.</summary>
    public static Entree Preparer(Frappe frappe)
    {
        // Touches « étendues » : Impr. écran, Windows, Inser, Suppr et le bloc de navigation.
        var drapeaux = frappe.Touche is (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E or 0x5B ? 0x1u : 0u;
        if (frappe.Relache)
            drapeaux |= 0x2u;
        return new Entree { Type = 1, Donnees = new() { Clavier = new() { Touche = frappe.Touche, Drapeaux = drapeaux } } };
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nombre, Entree[] entrees, int taille);

    // Structure INPUT de Windows. Le membre souris, le plus grand, fixe la taille attendue par SendInput.
    [StructLayout(LayoutKind.Sequential)]
    public struct Entree
    {
        public uint Type;
        public Union Donnees;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct Union
    {
        [FieldOffset(0)] public Souris Souris;
        [FieldOffset(0)] public Frappement Clavier;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Souris
    {
        public int X, Y;
        public uint Molette, Drapeaux, Instant;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Frappement
    {
        public ushort Touche, Balayage;
        public uint Drapeaux, Instant;
        public nint Extra;
    }
}
