using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using TranscribeEverything;
using Xunit;

namespace Tests;

/// <summary>
/// Les vrais outils : ffmpeg (celui de Download Everything, sinon le PATH), whisper.cpp copié à côté des tests et le
/// modèle rapide de modeles\. La parole vient de la voix de synthèse française de Windows.
/// </summary>
public sealed class EnVraiTests : IDisposable
{
    private readonly string _dossier = Path.Combine(Path.GetTempPath(), "essais-transcribe-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> _journal = new();

    public EnVraiTests() => Directory.CreateDirectory(_dossier);

    public void Dispose()
    {
        try { Directory.Delete(_dossier, true); } catch (IOException) { }
    }

    private static string Ffmpeg()
    {
        var de = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Download Everything", "ffmpeg.exe");
        return File.Exists(de) ? de : "ffmpeg.exe";
    }

    private static string Modele()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var chemin = Path.Combine(d.FullName, "modeles", Transcription.ModeleRapide.Fichier);
            if (File.Exists(chemin)) return chemin;
        }
        throw new FileNotFoundException("Modèle absent : lancer preparer-modele.ps1");
    }

    private Moteur NouveauMoteur() => new(Ffmpeg(), Path.Combine(AppContext.BaseDirectory, "whisper.dll"), _journal.Add);

    /// <summary>Une phrase dite par la voix française de Windows, enregistrée en WAV 22 kHz stéréo (pas le format de whisper).</summary>
    private string Parole(string phrase)
    {
        var wav = Path.Combine(_dossier, "parole.wav");
        using var voix = new SpeechSynthesizer();
        var francaise = voix.GetInstalledVoices().FirstOrDefault(v => v.VoiceInfo.Culture.Name.StartsWith("fr"));
        if (francaise is not null) voix.SelectVoice(francaise.VoiceInfo.Name);
        voix.SetOutputToWaveFile(wav, new SpeechAudioFormatInfo(22050, AudioBitsPerSample.Sixteen, AudioChannel.Stereo));
        voix.Speak(phrase);
        voix.SetOutputToNull();
        return wav;
    }

    private void Ffmpeg(params string[] arguments)
    {
        var info = new ProcessStartInfo(Ffmpeg()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public async Task Un_vocal_en_mp3_est_mis_par_ecrit()
    {
        // Un vrai trajet : un MP3 (comme un vocal), ffmpeg en tire le WAV de whisper, whisper l'écrit.
        var mp3 = Path.Combine(_dossier, "vocal.mp3");
        Ffmpeg("-hide_banner", "-y", "-i", Parole("Bonjour, ceci est un essai de transcription. Le chat dort sur le canapé de la maison."), mp3);
        using var moteur = NouveauMoteur();
        var wav = Path.Combine(_dossier, "pour-whisper.wav");

        var duree = await moteur.ExtraireLeSon(mp3, wav, CancellationToken.None);
        Assert.InRange(duree.TotalSeconds, 3, 15);

        var parts = new List<double>();
        var langue = "";
        var morceaux = new List<Morceau>();
        await foreach (var m in moteur.Transcrire(wav, Modele(), "auto", parts.Add, l => langue = l, CancellationToken.None))
            morceaux.Add(m);

        var texte = Transcription.MettreEnForme(morceaux, Format.Texte).ToLowerInvariant();
        Assert.Contains("bonjour", texte);
        Assert.Contains("chat", texte);
        Assert.Contains("canapé", texte);
        Assert.Contains("maison", texte);
        Assert.Equal("fr", langue);
        Assert.All(morceaux, m => Assert.True(m.Fin >= m.Debut));
        Assert.NotEmpty(parts);
    }

    [Fact]
    public async Task Une_video_sans_son_le_dit()
    {
        var video = Path.Combine(_dossier, "muette.mp4");
        Ffmpeg("-hide_banner", "-y", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", video);
        using var moteur = NouveauMoteur();
        var echec = await Assert.ThrowsAsync<EchecDeTranscription>(() =>
            moteur.ExtraireLeSon(video, Path.Combine(_dossier, "x.wav"), CancellationToken.None));
        Assert.Equal("Il n'y a pas de son dans ce fichier.", echec.Message);
    }

    [Fact]
    public async Task Un_faux_fichier_le_dit()
    {
        var faux = Path.Combine(_dossier, "pas-une-video.mp4");
        await File.WriteAllTextAsync(faux, "ceci n'est pas une vidéo");
        using var moteur = NouveauMoteur();
        var echec = await Assert.ThrowsAsync<EchecDeTranscription>(() =>
            moteur.ExtraireLeSon(faux, Path.Combine(_dossier, "x.wav"), CancellationToken.None));
        Assert.Equal("Ce fichier n'a pas pu être lu.", echec.Message);
    }

    [Fact]
    public async Task Un_silence_ne_donne_aucun_texte()
    {
        var wav = Path.Combine(_dossier, "silence.wav");
        Ffmpeg("-hide_banner", "-y", "-f", "lavfi", "-i", "anullsrc=r=16000:cl=mono", "-t", "5", "-c:a", "pcm_s16le", wav);
        using var moteur = NouveauMoteur();
        var morceaux = new List<Morceau>();
        await foreach (var m in moteur.Transcrire(wav, Modele(), "fr", _ => { }, _ => { }, CancellationToken.None)) morceaux.Add(m);
        Assert.Empty(morceaux);
    }

    [Fact]
    public async Task Arreter_coupe_la_transcription()
    {
        var wav = Path.Combine(_dossier, "long.wav");
        Ffmpeg("-hide_banner", "-y", "-stream_loop", "8", "-i", Parole("Une phrase qui se répète pour faire un long enregistrement."),
               "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav);
        using var moteur = NouveauMoteur();
        using var arret = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var chrono = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in moteur.Transcrire(wav, Modele(), "fr", _ => { }, _ => { }, arret.Token)) { }
        });
        Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(30), $"arrêt en {chrono.Elapsed}");
    }

    // ------------------------------------------------------- téléchargement

    /// <summary>Un petit serveur sur ce PC qui sert ces octets, pour essayer le téléchargement sans Internet.</summary>
    private static (HttpListener Serveur, string Adresse) Servir(byte[] contenu)
    {
        for (var essai = 0; ; essai++)
        {
            var port = Random.Shared.Next(41000, 49000);
            var serveur = new HttpListener();
            serveur.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { serveur.Start(); }
            catch (HttpListenerException) when (essai < 5) { continue; }
            _ = Task.Run(async () =>
            {
                while (serveur.IsListening)
                {
                    try
                    {
                        var c = await serveur.GetContextAsync();
                        c.Response.ContentLength64 = contenu.Length;
                        await c.Response.OutputStream.WriteAsync(contenu);
                        c.Response.Close();
                    }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
                }
            });
            return (serveur, $"http://127.0.0.1:{port}/modele.bin");
        }
    }

    [Fact]
    public async Task Un_modele_telecharge_et_verifie_prend_sa_place()
    {
        var contenu = RandomNumberGenerator.GetBytes(300_000);
        var (serveur, adresse) = Servir(contenu);
        using var _ = serveur;
        var modele = new Modele("modele.bin", contenu.Length, Convert.ToHexStringLower(SHA256.HashData(contenu)), adresse);
        var destination = Path.Combine(_dossier, "profil", "modele.bin");
        double derniere = 0;
        await Moteur.TelechargerLeModele(modele, destination, new SynchroneProgress(p => derniere = p), CancellationToken.None);
        Assert.Equal(contenu, await File.ReadAllBytesAsync(destination));
        Assert.Equal(1, derniere);
        Assert.False(File.Exists(destination + ".partiel"));
    }

    [Fact]
    public async Task Un_modele_qui_ne_correspond_pas_est_refuse_sans_rien_laisser()
    {
        var contenu = RandomNumberGenerator.GetBytes(100_000);
        var (serveur, adresse) = Servir(contenu);
        using var _ = serveur;
        var modele = new Modele("modele.bin", contenu.Length, new string('0', 64), adresse);
        var destination = Path.Combine(_dossier, "profil", "modele.bin");
        var echec = await Assert.ThrowsAsync<EchecDeTranscription>(() =>
            Moteur.TelechargerLeModele(modele, destination, new SynchroneProgress(_ => { }), CancellationToken.None));
        Assert.Contains("empreinte", echec.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".partiel"));
    }

    private sealed class SynchroneProgress(Action<double> action) : IProgress<double>
    {
        public void Report(double value) => action(value);
    }
}
