using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace TranscribeEverything;

/// <summary>Les teintes dont le code a besoin, les mêmes que dans la palette de la fenêtre.</summary>
internal static class Teintes
{
    public static readonly Brush Douce = Figee(0xA3, 0xA3, 0xA3);
    public static readonly Brush Signal = Figee(0xFF, 0xB0, 0x00);
    public static readonly Brush Reussite = Figee(0x5F, 0xD3, 0x8D);
    public static readonly Brush Alerte = Figee(0xFF, 0x6B, 0x5E);

    private static Brush Figee(byte rouge, byte vert, byte bleu)
    {
        var pinceau = new SolidColorBrush(Color.FromRgb(rouge, vert, bleu));
        pinceau.Freeze();
        return pinceau;
    }
}

/// <summary>Un fichier de la liste : son genre, son poids puis sa durée, et où il en est.</summary>
public sealed class Element : INotifyPropertyChanged
{
    private string _info;
    private string _etat = "en attente";
    private Brush _couleur = Teintes.Douce;

    public Element(string chemin)
    {
        Chemin = chemin;
        Nom = Path.GetFileName(chemin);
        Type = Transcription.Genre(chemin) ?? Scan.Genre(chemin) ?? "";
        try
        {
            _info = Lisible(new FileInfo(chemin).Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _info = "";
        }
    }

    public string Chemin { get; }
    public string Nom { get; }
    public string Type { get; }

    /// <summary>Vrai une fois le texte écrit, pour ne pas le refaire au lancement suivant.</summary>
    public bool Fait { get; set; }

    /// <summary>Le fichier de texte écrit, une fois fait.</summary>
    public string? Sortie { get; set; }

    /// <summary>Le poids du fichier, puis la durée du son une fois connue.</summary>
    public string Info
    {
        get => _info;
        set
        {
            _info = value;
            Prevenir(nameof(Info));
        }
    }

    public string Etat => _etat;
    public Brush Couleur => _couleur;

    public void Marquer(string etat, Brush couleur)
    {
        _etat = etat;
        _couleur = couleur;
        Prevenir(nameof(Etat));
        Prevenir(nameof(Couleur));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Prevenir(string propriete) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propriete));

    public static string Lisible(long octets)
    {
        const double Mo = 1024 * 1024;
        if (octets >= 1024 * Mo) return $"{octets / (1024 * Mo):0.00} Go";
        if (octets >= 10 * Mo) return $"{octets / Mo:0} Mo";
        if (octets >= Mo) return $"{octets / Mo:0.0} Mo";
        return $"{Math.Max(1, octets / 1024)} Ko";
    }
}
