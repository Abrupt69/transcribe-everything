using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TranscribeEverything;
using Xunit;

namespace Tests;

public class ScanTests
{
    [Theory]
    [InlineData(@"C:\a\IMG_2041.JPG", "IMAGE")]
    [InlineData(@"C:\a\capture.png", "IMAGE")]
    [InlineData(@"C:\a\photo.heic", "IMAGE")]
    [InlineData(@"C:\a\Contrat signé.pdf", "PDF")]
    [InlineData(@"C:\a\Réunion.mp4", null)]
    [InlineData(@"C:\a\notes.txt", null)]
    public void Les_images_et_les_pdf_sont_des_scans(string chemin, string? genre) => Assert.Equal(genre, Scan.Genre(chemin));

    private static LigneLue L(double haut, string texte, double hauteur = 20) => new(haut, haut + hauteur, texte);

    [Fact]
    public void Un_blanc_sur_la_page_ouvre_un_paragraphe()
    {
        var texte = Scan.MettreEnPage([L(0, "Cher Dorian,"), L(50, "La soirée commence"), L(74, "à 21 heures."), L(130, " Bien à toi "), L(155, "  ")]);
        Assert.Equal("Cher Dorian,\r\n\r\nLa soirée commence\r\nà 21 heures.\r\n\r\nBien à toi", texte);
    }

    [Fact]
    public void Quand_la_lecture_remonte_la_page_c_est_une_nouvelle_colonne()
    {
        var texte = Scan.MettreEnPage([L(100, "colonne un"), L(124, "suite"), L(100, "colonne deux")]);
        Assert.Equal("colonne un\r\nsuite\r\n\r\ncolonne deux", texte);
    }

    [Fact]
    public void Rien_a_lire_donne_un_texte_vide() => Assert.Equal("", Scan.MettreEnPage([]));

    [Fact]
    public void Les_pages_sont_annoncees_et_les_vides_sautees()
    {
        Assert.Equal("seule", Scan.Assembler(["seule"]));
        Assert.Equal("— Page 1 —\r\n\r\nun\r\n\r\n— Page 3 —\r\n\r\ntrois", Scan.Assembler(["un", "", "trois"]));
    }

    [Fact]
    public void Une_langue_absente_de_windows_laisse_la_place_a_celle_du_pc()
    {
        var (_, francais) = Scan.Lecteur("fr");
        Assert.Contains("Fran", francais);
        var (lecteur, _) = Scan.Lecteur("xx");
        Assert.NotNull(lecteur);
    }
}

/// <summary>La vraie lecture de Windows, sur une image et un PDF fabriqués ici.</summary>
public class ScanEnVraiTests : IDisposable
{
    private readonly string _dossier = Directory.CreateTempSubdirectory("scan-essai-").FullName;

    public void Dispose() => Directory.Delete(_dossier, true);

    /// <summary>Une image de texte noir sur blanc, dessinée par WPF (sur un fil STA, comme WPF l'exige).</summary>
    private string Image(string nom, string texte, double taille, int largeur, int hauteur)
    {
        var chemin = Path.Combine(_dossier, nom);
        var fil = new Thread(() =>
        {
            var dessin = new DrawingVisual();
            using (var d = dessin.RenderOpen())
            {
                d.DrawRectangle(Brushes.White, null, new Rect(0, 0, largeur, hauteur));
                var mise = new FormattedText(texte, CultureInfo.GetCultureInfo("fr-FR"), FlowDirection.LeftToRight,
                                             new Typeface("Arial"), taille, Brushes.Black, 1.0);
                d.DrawText(mise, new Point(40, 30));
            }
            var image = new RenderTargetBitmap(largeur, hauteur, 96, 96, PixelFormats.Pbgra32);
            image.Render(dessin);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var flux = File.Create(chemin);
            png.Save(flux);
        });
        fil.SetApartmentState(ApartmentState.STA);
        fil.Start();
        fil.Join();
        return chemin;
    }

    /// <summary>Un PDF minimal, une ligne de texte par page (Helvetica), écrit à la main avec sa table des positions.</summary>
    private string Pdf(string nom, params string[] pages)
    {
        var objets = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>" };
        var premierePage = 4;
        var enfants = string.Join(" ", pages.Select((_, i) => $"{premierePage + 2 * i} 0 R"));
        objets.Add($"<< /Type /Pages /Kids [{enfants}] /Count {pages.Length} >>");
        objets.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        for (var i = 0; i < pages.Length; i++)
        {
            var flux = $"BT /F1 28 Tf 60 700 Td ({pages[i]}) Tj ET";
            objets.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {premierePage + 2 * i + 1} 0 R >>");
            objets.Add($"<< /Length {flux.Length} >>\nstream\n{flux}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var positions = new List<int>();
        for (var i = 0; i < objets.Count; i++)
        {
            positions.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objets[i]}\nendobj\n");
        }
        var table = pdf.Length;
        pdf.Append($"xref\n0 {objets.Count + 1}\n0000000000 65535 f \n");
        foreach (var p in positions) pdf.Append($"{p:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objets.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        var chemin = Path.Combine(_dossier, nom);
        File.WriteAllText(chemin, pdf.ToString(), Encoding.ASCII);
        return chemin;
    }

    [Fact]
    public async Task Le_texte_d_une_image_est_lu_en_francais()
    {
        var image = Image("affiche.png", "Bonjour Dorian\nLa soirée commence à 21 heures.", 48, 1400, 260);
        var avancement = new List<double>();
        var lu = await Scan.Lire(image, "fr", avancement.Add, CancellationToken.None);
        Assert.Contains("Bonjour Dorian", lu.Texte);
        Assert.Contains("soirée commence à 21 heures", lu.Texte);
        Assert.Equal(1, lu.Pages);
        Assert.Equal([1.0], avancement);
    }

    [Fact]
    public async Task Une_petite_capture_d_ecran_se_lit_aussi()
    {
        // Des lettres de 14 pixels, comme sur un écran : l'image est agrandie avant d'être lue.
        var image = Image("capture.png", "Rendez-vous lundi au bureau", 14, 300, 70);
        var lu = await Scan.Lire(image, "auto", null, CancellationToken.None);
        Assert.Contains("Rendez-vous lundi au bureau", lu.Texte);
    }

    [Fact]
    public async Task Chaque_page_d_un_pdf_est_lue_et_annoncee()
    {
        var pdf = Pdf("facture.pdf", "Facture numero 2041", "Total a payer 350 euros");
        var avancement = new List<double>();
        var lu = await Scan.Lire(pdf, "fr", avancement.Add, CancellationToken.None);
        Assert.Equal(2, lu.Pages);
        Assert.Contains("— Page 1 —", lu.Texte);
        Assert.Contains("Facture numero 2041", lu.Texte);
        Assert.Contains("— Page 2 —", lu.Texte);
        Assert.Contains("350 euros", lu.Texte);
        Assert.Equal([0.5, 1.0], avancement);
    }

    [Fact]
    public async Task Un_faux_pdf_est_un_echec_explique()
    {
        var faux = Path.Combine(_dossier, "faux.pdf");
        File.WriteAllText(faux, "ceci n'est pas un PDF");
        var echec = await Assert.ThrowsAsync<EchecDeTranscription>(() => Scan.Lire(faux, "fr", null, CancellationToken.None));
        Assert.Contains("PDF illisible", echec.Message);
    }
}
