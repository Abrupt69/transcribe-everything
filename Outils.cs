using System.IO;
using System.Reflection;

namespace TranscribeEverything;

/// <summary>
/// Où trouver ffmpeg, les bibliothèques de whisper.cpp et les modèles. Tout vit dans le dossier de l'appli dans le
/// profil (%LOCALAPPDATA%\Transcribe Everything), où l'exécutable dépose ce qu'il transporte au premier lancement,
/// une fois pour toutes. ffmpeg peut aussi venir de Download Everything ou du PATH.
/// </summary>
internal static class Outils
{
    private const string NomAssemblage = "TranscribeEverything.Charge";
    private const string PrefixeNatif = "natif/";

    private static string Profil => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Pour les essais : « TRANSCRIBE_EVERYTHING_DOSSIER » remplace le dossier du profil.</summary>
    public static string Dossier { get; } =
        Environment.GetEnvironmentVariable("TRANSCRIBE_EVERYTHING_DOSSIER") is { Length: > 0 } essai
            ? essai
            : Path.Combine(Profil, "Transcribe Everything");

    // Écrit en dernier : sa présence dit que le dépôt est allé au bout.
    private static string Temoin => Path.Combine(Dossier, "outils-complets-1.txt");

    /// <summary>
    /// Le chargeur de Whisper.net cherche « runtimes\win-x64\whisper.dll » dans le dossier du chemin qu'on lui donne.
    /// Ce chemin n'a pas besoin d'exister, seul son dossier compte.
    /// </summary>
    public static string BibliothequeWhisper => Path.Combine(Dossier, "whisper.dll");

    public static bool WhisperPresent => File.Exists(Temoin) && File.Exists(Path.Combine(Dossier, "runtimes", "win-x64", "whisper.dll"));

    public static string CheminDuModele(Modele modele) => Path.Combine(Dossier, modele.Fichier);

    public static bool ModelePresent(Modele modele)
    {
        try
        {
            var info = new FileInfo(CheminDuModele(modele));
            return info.Exists && info.Length == modele.Taille;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static string? TrouverFfmpeg() =>
        Ici("ffmpeg.exe") ?? Existant(Path.Combine(Profil, "Download Everything", "ffmpeg.exe")) ?? DansLePath("ffmpeg.exe");

    private static string? Ici(string nom)
    {
        var chemin = Path.Combine(Dossier, nom);
        return File.Exists(Temoin) && File.Exists(chemin) ? chemin : null;
    }

    private static string? Existant(string chemin) => File.Exists(chemin) ? chemin : null;

    private static string? DansLePath(string nom)
    {
        foreach (var dossier in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidat = Path.Combine(dossier.Trim('"'), nom);
                if (File.Exists(candidat)) return candidat;
            }
            catch (ArgumentException)
            {
                // Une entrée du PATH mal écrite ne doit pas empêcher de lire les suivantes.
            }
        }
        return null;
    }

    /// <summary>Faut-il déposer ce que l'exécutable transporte ? Oui tant que le dépôt n'est pas allé au bout.</summary>
    public static bool ADeposer => !File.Exists(Temoin) || !WhisperPresent || !ModelePresent(Transcription.ModeleRapide);

    /// <summary>
    /// Dépose dans le profil ffmpeg, whisper.cpp et le modèle rapide. Rend faux si l'exécutable n'en transporte pas
    /// (lancé depuis Visual Studio, par exemple) ou si le disque refuse.
    /// </summary>
    public static bool Deployer()
    {
        Assembly charge;
        try
        {
            charge = Assembly.Load(new AssemblyName(NomAssemblage));
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return false;
        }

        // Les bibliothèques d'abord, les programmes ensuite : un programme n'apparaît qu'une fois ce dont il dépend en place.
        var noms = charge.GetManifestResourceNames()
            .OrderBy(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (noms.Length == 0) return false;

        try
        {
            Directory.CreateDirectory(Dossier);
            foreach (var nom in noms)
            {
                var cible = nom.StartsWith(PrefixeNatif, StringComparison.Ordinal)
                    ? Path.Combine(Dossier, "runtimes", "win-x64", nom[PrefixeNatif.Length..])
                    : Path.Combine(Dossier, nom);
                using var source = charge.GetManifestResourceStream(nom)!;
                if (File.Exists(cible) && new FileInfo(cible).Length == source.Length) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
                var provisoire = cible + ".partiel";
                using (var sortie = new FileStream(provisoire, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                    source.CopyTo(sortie);
                File.Move(provisoire, cible, overwrite: true);
            }
            File.WriteAllText(Temoin, $"Outils déposés le {DateTime.Now:dd/MM/yyyy} par Transcribe Everything.");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
