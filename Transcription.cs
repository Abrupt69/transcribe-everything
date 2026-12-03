using System.Globalization;
using System.IO;
using System.Text;

namespace TranscribeEverything;

/// <summary>Ce que l'on obtient : du texte simple, du texte daté, ou des sous-titres.</summary>
public enum Format { Texte, AvecLesTemps, Srt, Vtt }

/// <summary>Rapide : le modèle embarqué (small). Très précis : le grand modèle (large-v3-turbo), téléchargé une fois.</summary>
public enum Precision { Rapide, TresPrecis }

/// <summary>Un passage reconnu : de quand à quand, et ce qui s'y dit.</summary>
public sealed record Morceau(TimeSpan Debut, TimeSpan Fin, string Texte);

/// <summary>Une langue proposée : son code pour whisper (« auto » : reconnue toute seule) et son nom.</summary>
public sealed record Langue(string Code, string Nom);

/// <summary>Un modèle de reconnaissance : son fichier, sa taille et son empreinte SHA-256, d'où il se télécharge.</summary>
public sealed record Modele(string Fichier, long Taille, string Empreinte, string Adresse);

/// <summary>
/// Tout ce qui ne dépend ni de la fenêtre ni de whisper : quels fichiers sont lus, où va le texte, et sa mise en forme.
/// D'où les tests.
/// </summary>
public static class Transcription
{
    public static readonly Langue[] Langues =
    [
        new("auto", "Automatique"),
        new("fr", "Français"),
        new("en", "Anglais"),
        new("es", "Espagnol"),
        new("de", "Allemand"),
        new("it", "Italien"),
    ];

    public static readonly Modele ModeleRapide = new(
        "ggml-small-q5_1.bin", 190_085_487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb",
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin");

    public static readonly Modele ModelePrecis = new(
        "ggml-large-v3-turbo-q5_0.bin", 574_041_195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2",
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin");

    public static Modele ModeleDe(Precision precision) => precision == Precision.TresPrecis ? ModelePrecis : ModeleRapide;

    private static readonly HashSet<string> ExtensionsVideo = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".m4v", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts", ".3gp", ".flv",
    };

    private static readonly HashSet<string> ExtensionsSon = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".flac", ".wma", ".aiff", ".aif", ".amr", ".mka", ".weba", ".caf",
    };

    /// <summary>« VIDÉO », « SON », ou null si l'appli ne sait pas en tirer de son.</summary>
    public static string? Genre(string chemin)
    {
        var extension = Path.GetExtension(chemin);
        if (ExtensionsVideo.Contains(extension)) return "VIDÉO";
        if (ExtensionsSon.Contains(extension)) return "SON";
        return null;
    }

    public static string Extension(Format format) => format switch
    {
        Format.Srt => ".srt",
        Format.Vtt => ".vtt",
        _ => ".txt",
    };

    /// <summary>
    /// À côté de l'original, du même nom : « Réunion.mp4 » donne « Réunion.txt ». Si ce nom est déjà pris, « Réunion (2).txt »,
    /// et ainsi de suite : un texte déjà là n'est jamais écrasé.
    /// </summary>
    public static string CheminDeSortie(string original, Format format, Func<string, bool>? existe = null)
    {
        existe ??= File.Exists;
        var dossier = Path.GetDirectoryName(original) ?? "";
        var nom = Path.GetFileNameWithoutExtension(original);
        var extension = Extension(format);
        var chemin = Path.Combine(dossier, nom + extension);
        for (var n = 2; existe(chemin); n++) chemin = Path.Combine(dossier, $"{nom} ({n}){extension}");
        return chemin;
    }

    /// <summary>
    /// Ce que whisper invente parfois sur un silence ou une musique : les génériques des sous-titres qui ont servi à
    /// l'entraîner. Un passage qui n'est que cela est écarté.
    /// </summary>
    private static readonly string[] Inventions =
    [
        "amara.org", "sous-titrage st' 501", "sous-titrage st'501", "sous-titrage société radio-canada",
        "sous-titres réalisés par", "[blank_audio]", "[ silence ]", "[silence]",
    ];

    /// <summary>Le passage nettoyé (espaces en trop), ou null s'il est vide ou inventé.</summary>
    public static Morceau? Nettoyer(Morceau morceau)
    {
        var texte = string.Join(' ', morceau.Texte.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // « ... » seul : ce que whisper rend sur un silence. Un passage sans lettre ni chiffre n'apporte rien.
        if (!texte.Any(char.IsLetterOrDigit)) return null;
        var minuscule = texte.ToLowerInvariant();
        if (Inventions.Any(minuscule.Contains)) return null;
        return morceau with { Texte = texte };
    }

    /// <summary>Un silence d'au moins cette durée entre deux passages ouvre un nouveau paragraphe.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5);

    /// <summary>Le texte final, dans le format choisi.</summary>
    public static string MettreEnForme(IReadOnlyList<Morceau> morceaux, Format format)
    {
        var sortie = new StringBuilder();
        switch (format)
        {
            case Format.Texte:
                for (var i = 0; i < morceaux.Count; i++)
                {
                    if (i > 0) sortie.Append(morceaux[i].Debut - morceaux[i - 1].Fin >= Pause ? "\r\n\r\n" : " ");
                    sortie.Append(morceaux[i].Texte);
                }
                if (morceaux.Count > 0) sortie.Append("\r\n");
                break;
            case Format.AvecLesTemps:
                var long_ = morceaux.Count > 0 && morceaux[^1].Fin >= TimeSpan.FromHours(1);
                foreach (var m in morceaux) sortie.Append('[').Append(TempsCourt(m.Debut, long_)).Append("] ").Append(m.Texte).Append("\r\n");
                break;
            case Format.Srt:
                for (var i = 0; i < morceaux.Count; i++)
                {
                    var m = morceaux[i];
                    sortie.Append(i + 1).Append("\r\n")
                          .Append(TempsSrt(m.Debut)).Append(" --> ").Append(TempsSrt(FinVisible(m))).Append("\r\n")
                          .Append(m.Texte).Append("\r\n\r\n");
                }
                break;
            case Format.Vtt:
                sortie.Append("WEBVTT\r\n\r\n");
                foreach (var m in morceaux)
                    sortie.Append(TempsVtt(m.Debut)).Append(" --> ").Append(TempsVtt(FinVisible(m))).Append("\r\n")
                          .Append(m.Texte).Append("\r\n\r\n");
                break;
        }
        return sortie.ToString();
    }

    /// <summary>Un sous-titre reste au moins une demi-seconde à l'écran, même si whisper le date plus court.</summary>
    private static TimeSpan FinVisible(Morceau m) => m.Fin - m.Debut < TimeSpan.FromMilliseconds(500) ? m.Debut + TimeSpan.FromMilliseconds(500) : m.Fin;

    /// <summary>« 00:01:02,345 »</summary>
    public static string TempsSrt(TimeSpan t) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";

    /// <summary>« 00:01:02.345 »</summary>
    public static string TempsVtt(TimeSpan t) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";

    /// <summary>« 01:02 », ou « 1:01:02 » quand l'enregistrement dépasse l'heure.</summary>
    public static string TempsCourt(TimeSpan t, bool avecLesHeures) =>
        avecLesHeures ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";

    /// <summary>« 45 s », « 3 min 12 s », « 1 h 05 »</summary>
    public static string Duree(TimeSpan t)
    {
        if (t >= TimeSpan.FromHours(1)) return $"{(int)t.TotalHours} h {t.Minutes:00}";
        if (t >= TimeSpan.FromMinutes(1)) return $"{(int)t.TotalMinutes} min {t.Seconds:00} s";
        return $"{Math.Max(1, (int)Math.Round(t.TotalSeconds))} s";
    }

    /// <summary>
    /// ffmpeg tire le son de n'importe quel fichier (vidéo, vocal WhatsApp, réunion) et le donne comme whisper l'attend :
    /// WAV, 16 kHz, une seule voie, 16 bits. -vn : l'image est ignorée, -map 0:a:0 : la première piste de son.
    /// </summary>
    public static string[] ArgumentsFfmpeg(string entree, string wav) =>
    [
        "-hide_banner", "-nostdin", "-y", "-i", entree,
        "-map", "0:a:0", "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav,
    ];

    /// <summary>La durée d'un WAV tel que ffmpeg l'écrit pour whisper (16 000 échantillons de 2 octets par seconde).</summary>
    public static TimeSpan DureeDuWav(long octets) => TimeSpan.FromSeconds(Math.Max(0, octets - 44) / 32000.0);

    /// <summary>« Français » pour « fr », sinon le code tel quel. Sert à dire quelle langue whisper a reconnue.</summary>
    public static string NomDeLaLangue(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var connue = Langues.FirstOrDefault(l => l.Code == code);
        if (connue is not null) return connue.Nom;
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var nom = CultureInfo.GetCultureInfo("fr-FR").TextInfo.ToTitleCase(culture.DisplayName);
            return string.IsNullOrWhiteSpace(nom) ? code : nom;
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }
}
