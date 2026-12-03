using System.IO;
using System.Text;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace TranscribeEverything;

/// <summary>Une ligne lue dans une image : sa hauteur sur la page (haut et bas, en pixels) et son texte.</summary>
public sealed record LigneLue(double Haut, double Bas, string Texte);

/// <summary>Ce qu'un scan a donné : le texte, le nombre de pages lues, et la langue de lecture.</summary>
public sealed record Lu(string Texte, int Pages, string Langue);

/// <summary>
/// Scan : le texte écrit dans une photo, une capture d'écran ou un PDF scanné. La lecture (OCR) est celle de Windows
/// (Windows.Media.Ocr), sur ce PC, sans rien à télécharger ; les pages d'un PDF sont dessinées par le lecteur PDF de
/// Windows (Windows.Data.Pdf) puis lues comme des images. Ne connaît pas la fenêtre, d'où les tests.
/// </summary>
public static class Scan
{
    private static readonly HashSet<string> ExtensionsImage = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif",
    };

    /// <summary>« IMAGE », « PDF », ou null si ce n'est pas un document à lire.</summary>
    public static string? Genre(string chemin)
    {
        var extension = Path.GetExtension(chemin);
        if (ExtensionsImage.Contains(extension)) return "IMAGE";
        if (string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase)) return "PDF";
        return null;
    }

    public static bool EstUnScan(string chemin) => Genre(chemin) is not null;

    /// <summary>Points par pouce pour dessiner une page de PDF avant de la lire : la finesse d'un bon scanner.</summary>
    private const double Resolution = 300;

    /// <summary>
    /// Le lecteur pour la langue voulue (« fr », « en »… ou « auto »). Windows ne lit que les langues installées sur le
    /// PC ; pour une autre, ou en automatique, il prend la langue de Windows. La note dit ce qui a été pris.
    /// </summary>
    public static (OcrEngine Lecteur, string Langue) Lecteur(string code)
    {
        var installees = OcrEngine.AvailableRecognizerLanguages;
        if (installees.Count == 0)
            throw new EchecDeTranscription("Windows n'a aucune langue de lecture (OCR) installée : Paramètres > Heure et langue > Langue, ajouter le français.");
        if (code != "auto" && installees.FirstOrDefault(l => l.LanguageTag.StartsWith(code, StringComparison.OrdinalIgnoreCase)) is { } voulue)
            return (OcrEngine.TryCreateFromLanguage(voulue), voulue.DisplayName);
        var lecteur = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(installees[0]);
        return (lecteur, lecteur.RecognizerLanguage.DisplayName);
    }

    /// <summary>Lit tout le texte d'une image ou d'un PDF. L'avancement va de 0 à 1, page après page.</summary>
    public static async Task<Lu> Lire(string chemin, string codeLangue, Action<double>? avancement, CancellationToken arret)
    {
        var (lecteur, langue) = Lecteur(codeLangue);
        StorageFile fichier;
        try
        {
            fichier = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(chemin)).AsTask(arret);
        }
        catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException or ArgumentException)
        {
            throw new EchecDeTranscription($"Fichier illisible : {e.Message}");
        }

        if (Genre(chemin) == "PDF")
        {
            PdfDocument document;
            try
            {
                document = await PdfDocument.LoadFromFileAsync(fichier).AsTask(arret);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new EchecDeTranscription("PDF illisible : protégé par un mot de passe, ou abîmé.");
            }
            var pages = new List<string>();
            for (uint i = 0; i < document.PageCount; i++)
            {
                arret.ThrowIfCancellationRequested();
                using var page = document.GetPage(i);
                // La taille d'une page est donnée en pixels à 96 points par pouce.
                var echelle = Resolution / 96;
                var largeur = page.Size.Width * echelle;
                var hauteur = page.Size.Height * echelle;
                var reduction = Math.Min(1, OcrEngine.MaxImageDimension / Math.Max(largeur, hauteur));
                using var flux = new InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(flux, new PdfPageRenderOptions
                {
                    DestinationWidth = (uint)(largeur * reduction),
                    DestinationHeight = (uint)(hauteur * reduction),
                }).AsTask(arret);
                var decodeur = await BitmapDecoder.CreateAsync(flux).AsTask(arret);
                using var image = await Image(decodeur, arret);
                pages.Add(await LireUneImage(lecteur, image, arret));
                avancement?.Invoke((i + 1.0) / document.PageCount);
            }
            return new Lu(Assembler(pages), (int)document.PageCount, langue);
        }

        using (var flux = await fichier.OpenAsync(FileAccessMode.Read).AsTask(arret))
        {
            BitmapDecoder decodeur;
            try
            {
                decodeur = await BitmapDecoder.CreateAsync(flux).AsTask(arret);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new EchecDeTranscription("Image illisible : format non reconnu par Windows.");
            }
            using var image = await Image(decodeur, arret);
            var texte = await LireUneImage(lecteur, image, arret);
            avancement?.Invoke(1);
            return new Lu(texte, 1, langue);
        }
    }

    /// <summary>
    /// L'image prête à lire : dans le bon sens (orientation EXIF d'une photo de téléphone), réduite si elle dépasse ce que
    /// Windows sait lire, doublée si elle est petite (une capture d'écran : des lettres de quelques pixels se lisent mal).
    /// </summary>
    private static async Task<SoftwareBitmap> Image(BitmapDecoder decodeur, CancellationToken arret)
    {
        var plusGrand = Math.Max(decodeur.PixelWidth, decodeur.PixelHeight);
        var facteur = plusGrand > OcrEngine.MaxImageDimension ? (double)OcrEngine.MaxImageDimension / plusGrand
                    : plusGrand < 1200 ? 2.0
                    : 1.0;
        var transformation = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, decodeur.PixelWidth * facteur),
            ScaledHeight = (uint)Math.Max(1, decodeur.PixelHeight * facteur),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var image = await decodeur.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transformation,
                                                         ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(arret);
        return image;
    }

    private static async Task<string> LireUneImage(OcrEngine lecteur, SoftwareBitmap image, CancellationToken arret)
    {
        var resultat = await lecteur.RecognizeAsync(image).AsTask(arret);
        var lignes = resultat.Lines
            .Where(l => l.Words.Count > 0)
            .Select(l => new LigneLue(l.Words.Min(m => m.BoundingRect.Y), l.Words.Max(m => m.BoundingRect.Y + m.BoundingRect.Height), l.Text))
            .ToList();
        return MettreEnPage(lignes);
    }

    /// <summary>
    /// Les lignes lues remises en texte : une ligne par ligne, et une ligne vide là où la page laisse un blanc (un
    /// nouveau paragraphe), ou quand la lecture remonte la page (une nouvelle colonne).
    /// </summary>
    public static string MettreEnPage(IReadOnlyList<LigneLue> lignes)
    {
        var utiles = lignes.Where(l => !string.IsNullOrWhiteSpace(l.Texte)).ToList();
        if (utiles.Count == 0) return "";
        var hauteurs = utiles.Select(l => l.Bas - l.Haut).Order().ToList();
        var mediane = Math.Max(1, hauteurs[hauteurs.Count / 2]);
        var texte = new StringBuilder(utiles[0].Texte.Trim());
        for (var i = 1; i < utiles.Count; i++)
        {
            var avant = utiles[i - 1];
            var ligne = utiles[i];
            var blanc = ligne.Haut - avant.Bas;
            var paragraphe = blanc > 0.9 * mediane || ligne.Haut < avant.Haut - mediane;
            texte.Append(paragraphe ? "\r\n\r\n" : "\r\n").Append(ligne.Texte.Trim());
        }
        return texte.ToString();
    }

    /// <summary>Les pages d'un PDF bout à bout, chacune annoncée (sauf s'il n'y en a qu'une) ; les pages vides sont sautées.</summary>
    public static string Assembler(IReadOnlyList<string> pages)
    {
        if (pages.Count == 1) return pages[0];
        var texte = new StringBuilder();
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i].Length == 0) continue;
            if (texte.Length > 0) texte.Append("\r\n\r\n");
            texte.Append($"— Page {i + 1} —\r\n\r\n").Append(pages[i]);
        }
        return texte.ToString();
    }
}
