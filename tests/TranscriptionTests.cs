using TranscribeEverything;
using Xunit;

namespace Tests;

public class TranscriptionTests
{
    private static TimeSpan S(double secondes) => TimeSpan.FromSeconds(secondes);

    private static readonly Morceau[] Deux =
    [
        new(S(0), S(3.16), "Bonjour, ceci est un essai."),
        new(S(3.96), S(6.24), "Le chat dort."),
    ];

    [Theory]
    [InlineData(@"C:\a\Réunion.mp4", "VIDÉO")]
    [InlineData(@"C:\a\clip.MKV", "VIDÉO")]
    [InlineData(@"C:\a\PTT-20261203-WA0001.opus", "SON")]
    [InlineData(@"C:\a\vocal.ogg", "SON")]
    [InlineData(@"C:\a\memo.m4a", "SON")]
    [InlineData(@"C:\a\note.wav", "SON")]
    [InlineData(@"C:\a\photo.jpg", null)]
    [InlineData(@"C:\a\texte.txt", null)]
    [InlineData(@"C:\a\sans-extension", null)]
    public void Reconnait_ce_qui_contient_du_son(string chemin, string? genre) =>
        Assert.Equal(genre, Transcription.Genre(chemin));

    [Theory]
    [InlineData(Format.Texte, ".txt")]
    [InlineData(Format.AvecLesTemps, ".txt")]
    [InlineData(Format.Srt, ".srt")]
    [InlineData(Format.Vtt, ".vtt")]
    public void Chaque_format_a_son_extension(Format format, string extension) =>
        Assert.Equal(extension, Transcription.Extension(format));

    [Fact]
    public void Le_texte_arrive_a_cote_de_l_original_du_meme_nom() =>
        Assert.Equal(@"C:\Vidéos\Réunion du lundi.srt", Transcription.CheminDeSortie(@"C:\Vidéos\Réunion du lundi.mp4", Format.Srt, _ => false));

    [Fact]
    public void Un_texte_deja_la_n_est_jamais_ecrase()
    {
        var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\a\vocal.txt", @"C:\a\vocal (2).txt" };
        Assert.Equal(@"C:\a\vocal (3).txt", Transcription.CheminDeSortie(@"C:\a\vocal.opus", Format.Texte, pris.Contains));
    }

    [Fact]
    public void Le_texte_simple_fait_des_paragraphes_aux_silences()
    {
        Morceau[] morceaux =
        [
            new(S(0), S(2), "Premier."),
            new(S(2.5), S(4), "Même paragraphe."),
            new(S(6), S(8), "Après un silence."),
        ];
        Assert.Equal("Premier. Même paragraphe.\r\n\r\nAprès un silence.\r\n", Transcription.MettreEnForme(morceaux, Format.Texte));
    }

    [Fact]
    public void Le_texte_avec_les_temps_date_chaque_phrase() =>
        Assert.Equal("[00:00] Bonjour, ceci est un essai.\r\n[00:03] Le chat dort.\r\n",
                     Transcription.MettreEnForme(Deux, Format.AvecLesTemps));

    [Fact]
    public void Au_dela_d_une_heure_les_temps_ont_les_heures()
    {
        Morceau[] morceaux = [new(S(5), S(7), "Début."), new(S(3725), S(3727), "Fin.")];
        Assert.Equal("[0:00:05] Début.\r\n[1:02:05] Fin.\r\n", Transcription.MettreEnForme(morceaux, Format.AvecLesTemps));
    }

    [Fact]
    public void Les_sous_titres_srt_sont_numerotes_avec_des_virgules() =>
        Assert.Equal(
            "1\r\n00:00:00,000 --> 00:00:03,160\r\nBonjour, ceci est un essai.\r\n\r\n" +
            "2\r\n00:00:03,960 --> 00:00:06,240\r\nLe chat dort.\r\n\r\n",
            Transcription.MettreEnForme(Deux, Format.Srt));

    [Fact]
    public void Les_sous_titres_vtt_ont_leur_en_tete_et_des_points() =>
        Assert.Equal(
            "WEBVTT\r\n\r\n" +
            "00:00:00.000 --> 00:00:03.160\r\nBonjour, ceci est un essai.\r\n\r\n" +
            "00:00:03.960 --> 00:00:06.240\r\nLe chat dort.\r\n\r\n",
            Transcription.MettreEnForme(Deux, Format.Vtt));

    [Fact]
    public void Un_sous_titre_reste_au_moins_une_demi_seconde() =>
        Assert.Contains("00:00:10,000 --> 00:00:10,500", Transcription.MettreEnForme([new Morceau(S(10), S(10.1), "Oui.")], Format.Srt));

    [Fact]
    public void Rien_a_dire_donne_un_texte_vide() =>
        Assert.Equal("", Transcription.MettreEnForme([], Format.Texte));

    [Theory]
    [InlineData(3725.5, "01:02:05,500", "01:02:05.500")]
    [InlineData(0.04, "00:00:00,040", "00:00:00.040")]
    [InlineData(59.999, "00:00:59,999", "00:00:59.999")]
    public void Les_temps_des_sous_titres(double secondes, string srt, string vtt)
    {
        Assert.Equal(srt, Transcription.TempsSrt(S(secondes)));
        Assert.Equal(vtt, Transcription.TempsVtt(S(secondes)));
    }

    [Theory]
    [InlineData(45, "45 s")]
    [InlineData(0.2, "1 s")]
    [InlineData(192, "3 min 12 s")]
    [InlineData(3900, "1 h 05")]
    public void Les_durees_se_lisent(double secondes, string texte) =>
        Assert.Equal(texte, Transcription.Duree(S(secondes)));

    [Theory]
    [InlineData("  Bonjour   à   tous  ", "Bonjour à tous")]
    [InlineData(" Sous-titres réalisés par la communauté d'Amara.org", null)]
    [InlineData("Sous-titrage ST' 501", null)]
    [InlineData("[BLANK_AUDIO]", null)]
    [InlineData("   ", null)]
    [InlineData(" ...", null)]
    [InlineData("- -", null)]
    [InlineData("[Musique]", "[Musique]")]
    public void Les_passages_vides_ou_inventes_sont_ecartes(string brut, string? attendu) =>
        Assert.Equal(attendu, Transcription.Nettoyer(new Morceau(S(0), S(1), brut))?.Texte);

    [Fact]
    public void Ffmpeg_donne_le_son_comme_whisper_l_attend()
    {
        var a = Transcription.ArgumentsFfmpeg(@"C:\a\vidéo.mp4", @"C:\t\x.wav");
        Assert.Equal(@"C:\a\vidéo.mp4", a[Array.IndexOf(a, "-i") + 1]);
        Assert.Equal("16000", a[Array.IndexOf(a, "-ar") + 1]);
        Assert.Equal("1", a[Array.IndexOf(a, "-ac") + 1]);
        Assert.Equal("pcm_s16le", a[Array.IndexOf(a, "-c:a") + 1]);
        Assert.Equal("0:a:0", a[Array.IndexOf(a, "-map") + 1]);
        Assert.Contains("-vn", a);
        Assert.Contains("-nostdin", a);
        Assert.Equal(@"C:\t\x.wav", a[^1]);
    }

    [Fact]
    public void La_duree_du_wav_se_deduit_de_sa_taille() =>
        Assert.Equal(S(10), Transcription.DureeDuWav(44 + 320_000));

    [Theory]
    [InlineData("fr", "Français")]
    [InlineData("en", "Anglais")]
    [InlineData("", "")]
    [InlineData("xx-inconnu-zz", "xx-inconnu-zz")]
    public void Le_nom_de_la_langue_reconnue(string code, string nom) =>
        Assert.Equal(nom, Transcription.NomDeLaLangue(code));

    [Fact]
    public void Les_deux_modeles_sont_ceux_de_whisper_cpp()
    {
        Assert.Equal(Transcription.ModeleRapide, Transcription.ModeleDe(Precision.Rapide));
        Assert.Equal(Transcription.ModelePrecis, Transcription.ModeleDe(Precision.TresPrecis));
        Assert.All([Transcription.ModeleRapide, Transcription.ModelePrecis], m =>
        {
            Assert.StartsWith("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/", m.Adresse);
            Assert.EndsWith(m.Fichier, m.Adresse);
            Assert.Equal(64, m.Empreinte.Length);
        });
    }
}
