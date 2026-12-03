using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace TranscribeEverything;

/// <summary>Un échec à dire tel quel à l'utilisateur.</summary>
public sealed class EchecDeTranscription(string message) : Exception(message);

/// <summary>
/// Le travail : ffmpeg tire le son du fichier, whisper.cpp (par Whisper.net) le met par écrit, passage par passage.
/// Ne connaît pas la fenêtre, d'où les tests.
/// </summary>
public sealed class Moteur : IDisposable
{
    private readonly string _ffmpeg;
    private readonly Action<string> _journal;
    private WhisperFactory? _usine;
    private string? _modeleCharge;

    /// <param name="bibliotheque">Chemin dont le dossier contient « runtimes\win-x64\whisper.dll ».</param>
    public Moteur(string ffmpeg, string bibliotheque, Action<string> journal)
    {
        _ffmpeg = ffmpeg;
        _journal = journal;
        PreparerWhisper(bibliotheque);
    }

    private static readonly object Verrou = new();
    private static bool _whisperPrepare;

    /// <summary>Les réglages du chargeur ne comptent qu'avant la première usine : ils sont posés une fois.</summary>
    private static void PreparerWhisper(string bibliotheque)
    {
        lock (Verrou)
        {
            if (_whisperPrepare) return;
            RuntimeOptions.LibraryPath = bibliotheque;
            // Le processeur seul : rien à installer, et pareil sur tous les PC. Les cartes graphiques demanderaient
            // CUDA ou Vulkan, des centaines de Mo de plus dans l'exe pour un gain que la plupart n'auraient pas.
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
            _whisperPrepare = true;
        }
    }

    /// <summary>Le nombre de fils de calcul : les cœurs physiques, à peu près (la moitié des fils logiques), entre 2 et 8.</summary>
    public static int Fils => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    /// <summary>Tire le son du fichier en WAV 16 kHz mono. Rend sa durée.</summary>
    public async Task<TimeSpan> ExtraireLeSon(string entree, string wav, CancellationToken arret)
    {
        var info = new ProcessStartInfo(_ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var a in Transcription.ArgumentsFfmpeg(entree, wav)) info.ArgumentList.Add(a);

        using var processus = Process.Start(info) ?? throw new EchecDeTranscription("ffmpeg n'a pas pu démarrer.");
        var fin = new Queue<string>();
        var lecture = Task.Run(async () =>
        {
            while (await processus.StandardError.ReadLineAsync() is { } ligne)
            {
                lock (fin) { fin.Enqueue(ligne); if (fin.Count > 12) fin.Dequeue(); }
            }
        });
        _ = processus.StandardOutput.ReadToEndAsync();
        try
        {
            await processus.WaitForExitAsync(arret);
        }
        catch (OperationCanceledException)
        {
            try { processus.Kill(true); } catch (InvalidOperationException) { }
            throw;
        }
        await lecture;

        if (processus.ExitCode != 0 || !File.Exists(wav))
        {
            string[] dernieres;
            lock (fin) dernieres = fin.ToArray();
            foreach (var l in dernieres) _journal("  ffmpeg : " + l);
            var texte = string.Join('\n', dernieres);
            if (texte.Contains("matches no streams", StringComparison.OrdinalIgnoreCase)
                || texte.Contains("does not contain any stream", StringComparison.OrdinalIgnoreCase))
                throw new EchecDeTranscription("Il n'y a pas de son dans ce fichier.");
            throw new EchecDeTranscription("Ce fichier n'a pas pu être lu.");
        }
        return Transcription.DureeDuWav(new FileInfo(wav).Length);
    }

    /// <summary>
    /// Met le WAV par écrit. Les passages arrivent au fur et à mesure, déjà nettoyés. <paramref name="avancement"/> reçoit
    /// la part faite (0 à 1), <paramref name="langueReconnue"/> la langue que whisper a entendue.
    /// </summary>
    public async IAsyncEnumerable<Morceau> Transcrire(string wav, string modele, string langue,
        Action<double> avancement, Action<string> langueReconnue, [EnumeratorCancellation] CancellationToken arret)
    {
        if (_usine is null || _modeleCharge != modele)
        {
            _usine?.Dispose();
            _usine = null;
            try
            {
                _usine = await Task.Run(() => WhisperFactory.FromPath(modele), arret);
            }
            catch (Exception e) when (e is FileNotFoundException or DllNotFoundException or BadImageFormatException)
            {
                _journal("  whisper : " + e.Message);
                throw new EchecDeTranscription("Le moteur de reconnaissance n'a pas pu se charger (voir le journal).");
            }
            _modeleCharge = modele;
            _journal($"  whisper : {Path.GetFileName(modele)}, sur le processeur ({RuntimeOptions.LoadedLibrary}), {Fils} fils");
        }

        await using var processeur = _usine.CreateBuilder()
            .WithLanguage(langue)
            .WithThreads(Fils)
            .WithProgressHandler(p => avancement(p / 100.0))
            .Build();
        await using var son = File.OpenRead(wav);
        var langueDite = false;
        await foreach (var segment in processeur.ProcessAsync(son, arret))
        {
            if (!langueDite && !string.IsNullOrEmpty(segment.Language))
            {
                langueReconnue(segment.Language);
                langueDite = true;
            }
            if (Transcription.Nettoyer(new Morceau(segment.Start, segment.End, segment.Text)) is { } morceau) yield return morceau;
        }
    }

    public void Dispose()
    {
        _usine?.Dispose();
        _usine = null;
    }

    /// <summary>
    /// Télécharge un modèle dans le profil : d'abord en « .partiel », vérifié (taille et empreinte SHA-256), puis mis
    /// à sa place. Un téléchargement coupé ne laisse rien de cassé.
    /// </summary>
    public static async Task TelechargerLeModele(Modele modele, string destination, IProgress<double> avancement, CancellationToken arret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var partiel = destination + ".partiel";
        using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TranscribeEverything/1.0 (+https://github.com/Abrupt69/transcribe-everything)");
        try
        {
            using (var reponse = await client.GetAsync(modele.Adresse, HttpCompletionOption.ResponseHeadersRead, arret))
            {
                reponse.EnsureSuccessStatusCode();
                await using var entree = await reponse.Content.ReadAsStreamAsync(arret);
                await using var sortie = new FileStream(partiel, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var tampon = new byte[1 << 16];
                long recu = 0;
                int lu;
                while ((lu = await entree.ReadAsync(tampon, arret)) > 0)
                {
                    await sortie.WriteAsync(tampon.AsMemory(0, lu), arret);
                    sha.AppendData(tampon, 0, lu);
                    recu += lu;
                    avancement.Report(Math.Min(1, (double)recu / modele.Taille));
                }
                if (recu != modele.Taille)
                    throw new EchecDeTranscription($"Téléchargement incomplet ({recu} octets sur {modele.Taille}).");
                if (Convert.ToHexStringLower(sha.GetHashAndReset()) != modele.Empreinte)
                    throw new EchecDeTranscription("Le modèle reçu ne correspond pas à celui attendu (empreinte différente).");
            }
            File.Move(partiel, destination, overwrite: true);
        }
        catch (HttpRequestException e)
        {
            throw new EchecDeTranscription("Le téléchargement n'a pas pu se faire : " + e.Message);
        }
        finally
        {
            try { File.Delete(partiel); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
