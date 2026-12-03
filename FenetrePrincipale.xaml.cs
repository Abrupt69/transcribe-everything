using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

namespace TranscribeEverything;

public partial class FenetrePrincipale : Window
{
    private readonly ObservableCollection<Element> _elements = new();
    private readonly List<(RadioButton Touche, Langue Langue)> _langues = new();
    private Moteur? _moteur;
    private bool _pret;
    private CancellationTokenSource? _arret;
    private Element? _courant;
    private string? _dernierFichier;
    private bool _fermerApres;

    public FenetrePrincipale()
    {
        InitializeComponent();
        LogoPlaque.Source = Logo.Charger("icone.ico", 24);
        Liste.ItemsSource = _elements;
        _elements.CollectionChanged += (_, _) => { Rafraichir(); ChangerLeFormat(this, new RoutedEventArgs()); };

        var version = typeof(FenetrePrincipale).Assembly.GetName().Version;
        TexteVersion.Text = version is null ? "" : $"v{version.Major}.{version.Minor}";
        CreerLesTouchesDeLangue();

        // Des fichiers lâchés sur l'icône de l'exe, passés par « Ouvrir avec » ou par Everything arrivent dans la liste.
        Ajouter(Environment.GetCommandLineArgs().Skip(1));

        Loaded += async (_, _) => await PreparerLesOutils();
        ChangerLaPrecision(this, new RoutedEventArgs());
        Rafraichir();
    }

    /// <summary>La barre de titre prend la couleur du fond, comme dans les autres outils de la famille.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var poignee = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        // Couleurs au format de Windows, 0x00BBVVRR. Sans effet avant Windows 11, où la barre reste sombre standard.
        var fond = 0x00141414;
        var texte = 0x00A3A3A3;
        var sombre = 1;
        _ = DwmSetWindowAttribute(poignee, 35, ref fond, sizeof(int));     // DWMWA_CAPTION_COLOR
        _ = DwmSetWindowAttribute(poignee, 36, ref texte, sizeof(int));    // DWMWA_TEXT_COLOR
        _ = DwmSetWindowAttribute(poignee, 20, ref sombre, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr fenetre, int attribut, ref int valeur, int taille);

    /// <summary>Une touche par langue proposée, collées les unes aux autres comme les autres sélecteurs.</summary>
    private void CreerLesTouchesDeLangue()
    {
        var langues = Transcription.Langues;
        for (var i = 0; i < langues.Length; i++)
        {
            var touche = new RadioButton
            {
                Style = (Style)FindResource("Touche"),
                GroupName = "Langue",
                Content = langues[i].Nom,
                Width = i == 0 ? 116 : 100,
                Margin = new Thickness(i == 0 ? 0 : -1, 0, 0, 0),
                IsChecked = i == 0,
                Tag = new CornerRadius(i == 0 ? 2 : 0, i == langues.Length - 1 ? 2 : 0, i == langues.Length - 1 ? 2 : 0, i == 0 ? 2 : 0),
                ToolTip = i == 0
                    ? "La langue est reconnue toute seule, sur les premières secondes"
                    : $"Tout est en {langues[i].Nom.ToLowerInvariant()} : c'est plus sûr que de laisser deviner",
            };
            TouchesLangue.Children.Add(touche);
            _langues.Add((touche, langues[i]));
        }
    }

    // ---------------------------------------------------------------- outils

    private async Task PreparerLesOutils()
    {
        if (Outils.ADeposer)
        {
            // Premier lancement : ffmpeg, whisper.cpp et le modèle voyagent dans l'exe, ils sont posés dans le profil.
            TexteEtat.Text = "Préparation au premier lancement…";
            Barre.IsIndeterminate = true;
            await Task.Run(Outils.Deployer);
            Barre.IsIndeterminate = false;
        }

        var ffmpeg = Outils.TrouverFfmpeg();
        var whisper = Outils.WhisperPresent && Outils.ModelePresent(Transcription.ModeleRapide);
        if (ffmpeg is not null && whisper)
            // Écrit tout de suite quand on est déjà sur le fil de la fenêtre : les lignes restent dans l'ordre du travail.
            _moteur = new Moteur(ffmpeg, Outils.BibliothequeWhisper, ligne =>
            {
                if (Dispatcher.CheckAccess()) Ecrire(ligne);
                else Dispatcher.InvokeAsync(() => Ecrire(ligne));
            });

        var manque = new List<string>();
        if (ffmpeg is null) manque.Add("ffmpeg, qui lit le son des fichiers");
        if (!whisper) manque.Add("le moteur de reconnaissance vocale");
        Bandeau.Visibility = manque.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        TexteBandeau.Text = $"Introuvable sur ce poste : {string.Join(" et ", manque)}. Relancer l'appli le dépose à nouveau ; " +
                            "si cela ne suffit pas, le disque est peut-être plein.";
        TexteEtat.Text = _moteur is null ? "Indisponible" : "Prêt";
        _pret = _moteur is not null;
        Rafraichir();
    }

    // ----------------------------------------------------------------- liste

    private void Ajouter(IEnumerable<string> chemins)
    {
        var ignores = 0;
        foreach (var chemin in chemins)
        {
            if (Directory.Exists(chemin))
            {
                try
                {
                    var contenu = Directory.EnumerateFiles(chemin, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                        .Where(Lisible)
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    foreach (var fichier in contenu) AjouterUnFichier(fichier);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Dossier illisible, il n'apporte rien.
                }
            }
            else if (File.Exists(chemin))
            {
                if (!Lisible(chemin)) ignores++;
                else AjouterUnFichier(chemin);
            }
        }
        if (ignores > 0 && _arret is null)
            TexteEtat.Text = ignores == 1 ? "1 fichier laissé de côté : ni vidéo, ni son, ni image, ni PDF"
                                          : $"{ignores} fichiers laissés de côté : ni vidéos, ni sons, ni images, ni PDF";
    }

    /// <summary>Ce que l'appli sait mettre par écrit : la parole d'une vidéo ou d'un son, le texte d'une image ou d'un PDF.</summary>
    private static bool Lisible(string chemin) => Transcription.Genre(chemin) is not null || Scan.EstUnScan(chemin);

    private void AjouterUnFichier(string chemin)
    {
        if (_elements.Any(v => string.Equals(v.Chemin, chemin, StringComparison.OrdinalIgnoreCase))) return;
        _elements.Add(new Element(chemin));
    }

    private void ChoisirDesFichiers(object sender, RoutedEventArgs e)
    {
        var dialogue = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choisir des vidéos, des sons, des images ou des PDF à mettre par écrit",
            Multiselect = true,
            Filter = "Vidéos, sons, images et PDF|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.mpg;*.mpeg;*.ts;*.mts;*.3gp;*.flv;*.mp3;*.wav;*.m4a;*.aac;*.ogg;*.oga;*.opus;*.flac;*.wma;*.aiff;*.aif;*.amr;*.mka;*.weba;*.caf;*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.pdf"
                   + "|Vidéos et sons|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.mpg;*.mpeg;*.ts;*.mts;*.3gp;*.flv;*.mp3;*.wav;*.m4a;*.aac;*.ogg;*.oga;*.opus;*.flac;*.wma;*.aiff;*.aif;*.amr;*.mka;*.weba;*.caf"
                   + "|Images et PDF (Scan)|*.jpg;*.jpeg;*.jfif;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.pdf|Tous les fichiers|*.*",
        };
        if (dialogue.ShowDialog(this) == true) Ajouter(dialogue.FileNames);
    }

    private void ViderLaListe(object sender, RoutedEventArgs e)
    {
        _elements.Clear();
        if (_pret) TexteEtat.Text = "Prêt";
    }

    private void SurvolerAvecUnDepot(object sender, DragEventArgs e)
    {
        e.Effects = _arret is null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void RecevoirUnDepot(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_arret is not null) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] chemins) Ajouter(chemins);
    }

    /// <summary>Met chaque commande dans l'état qui convient, selon qu'un travail est en cours ou non.</summary>
    private void Rafraichir()
    {
        if (BoutonLancer is null) return;   // pendant la construction de la fenêtre
        var vide = _elements.Count == 0;
        var libre = _arret is null;

        ZoneVide.Visibility = vide ? Visibility.Visible : Visibility.Collapsed;
        ZoneListe.Visibility = vide ? Visibility.Collapsed : Visibility.Visible;
        BoutonAjouter.IsEnabled = libre;
        BoutonVider.IsEnabled = libre && !vide;

        foreach (var touche in _langues.Select(l => l.Touche).Concat([ChoixTexte, ChoixTemps, ChoixSrt, ChoixVtt, ChoixRapide, ChoixPrecis]))
        {
            touche.IsEnabled = libre;
            touche.Opacity = libre ? 1 : 0.5;
        }

        BoutonLancer.Content = libre ? "_Transcrire" : "A_rrêter";
        BoutonLancer.IsEnabled = !libre || (_pret && _elements.Any(v => !v.Fait));
    }

    // -------------------------------------------------------------- réglages

    private Format FormatChoisi =>
        ChoixTemps.IsChecked == true ? Format.AvecLesTemps
        : ChoixSrt.IsChecked == true ? Format.Srt
        : ChoixVtt.IsChecked == true ? Format.Vtt
        : Format.Texte;

    private Precision PrecisionChoisie => ChoixPrecis.IsChecked == true ? Precision.TresPrecis : Precision.Rapide;

    private Langue LangueChoisie => _langues.FirstOrDefault(l => l.Touche.IsChecked == true).Langue ?? Transcription.Langues[0];

    private void ChangerLeFormat(object sender, RoutedEventArgs e)
    {
        if (TexteFormat is null) return;   // pendant la construction de la fenêtre
        var exemple = _elements.FirstOrDefault()?.Nom ?? "Réunion.mp4";
        TexteFormat.Text = $"→ {Path.GetFileNameWithoutExtension(exemple)}{Transcription.Extension(FormatChoisi)}, à côté";
    }

    private void ChangerLaPrecision(object sender, RoutedEventArgs e)
    {
        if (TextePrecision is null) return;
        TextePrecision.Text = PrecisionChoisie == Precision.Rapide
            ? "Livré avec l'appli, environ 5 fois plus vite que la durée du son"
            : Outils.ModelePresent(Transcription.ModelePrecis)
                ? "Plus juste sur les noms et le bruit, à peu près la durée du son"
                : $"Se télécharge au premier usage : {Element.Lisible(Transcription.ModelePrecis.Taille)}, une seule fois";
    }

    // ---------------------------------------------------------- transcription

    private async void LancerOuArreter(object sender, RoutedEventArgs e)
    {
        if (_arret is not null)
        {
            _arret.Cancel();
            TexteEtat.Text = "Arrêt en cours…";
            return;
        }
        if (_moteur is null) return;

        var aFaire = _elements.Where(v => !v.Fait).ToList();
        if (aFaire.Count == 0) return;

        var format = FormatChoisi;
        var precision = PrecisionChoisie;
        var langue = LangueChoisie;
        var arret = new CancellationTokenSource();
        _arret = arret;
        Journal.Clear();
        Lecture.Clear();
        TexteResultat.Text = "";
        BoutonMontrer.Visibility = Visibility.Collapsed;
        Rafraichir();

        int faits = 0, muets = 0, rates = 0;
        var arrete = false;
        var dossierProvisoire = Path.Combine(Path.GetTempPath(), "Transcribe Everything");
        try
        {
            var modele = Transcription.ModeleDe(precision);
            if (aFaire.Any(v => !Scan.EstUnScan(v.Chemin)) && !Outils.ModelePresent(modele))
            {
                // Le modèle très précis, demandé pour la première fois : il se télécharge une fois pour toutes.
                if (!await TelechargerLeModele(modele, arret.Token)) return;
            }

            Directory.CreateDirectory(dossierProvisoire);
            for (var rang = 0; rang < aFaire.Count; rang++)
            {
                var element = aFaire[rang];
                _courant = element;
                var wav = Path.Combine(dossierProvisoire, $"{Guid.NewGuid():N}.wav");
                var chrono = Stopwatch.StartNew();
                try
                {
                    if (Scan.EstUnScan(element.Chemin))
                    {
                        // Scan : le texte écrit dans l'image ou le PDF, lu par Windows. Toujours en texte simple (.txt).
                        element.Marquer("lecture du texte", Teintes.Signal);
                        TexteEtat.Text = aFaire.Count > 1 ? $"{rang + 1} / {aFaire.Count} · {element.Nom} · lecture du texte" : $"{element.Nom} · lecture du texte";
                        Ecrire($"{element.Nom}");
                        var rs = rang;
                        Avancer(element, rs, aFaire.Count, 0);
                        var lu = await Scan.Lire(element.Chemin, langue.Code,
                            part => Dispatcher.InvokeAsync(() => { if (ReferenceEquals(_courant, element)) Avancer(element, rs, aFaire.Count, part); }),
                            arret.Token);
                        if (lu.Pages > 1) element.Info = $"{lu.Pages} pages";
                        Ecrire($"  lu en {lu.Langue}");
                        if (lu.Texte.Length == 0)
                        {
                            element.Fait = true;
                            element.Marquer("aucun texte", Teintes.Douce);
                            Ecrire("  aucun texte trouvé, rien n'est écrit");
                            muets++;
                            continue;
                        }
                        LigneTexte.Visibility = Visibility.Visible;
                        Lecture.AppendText((aFaire.Count > 1 ? (Lecture.Text.Length > 0 ? "\r\n\r\n" : "") + $"— {element.Nom} —\r\n\r\n" : "") + lu.Texte);
                        var sortieScan = Transcription.CheminDeSortie(element.Chemin, Format.Texte);
                        await File.WriteAllTextAsync(sortieScan, lu.Texte + "\r\n", new UTF8Encoding(false), CancellationToken.None);
                        element.Sortie = sortieScan;
                        element.Fait = true;
                        element.Marquer("terminé", Teintes.Reussite);
                        _dernierFichier = sortieScan;
                        faits++;
                        var pages = lu.Pages > 1 ? $"{lu.Pages} pages lues" : "lu";
                        TexteResultat.Text = $"{Path.GetFileName(sortieScan)} · {pages} en {Transcription.Duree(chrono.Elapsed)}";
                        Ecrire($"  écrit : {sortieScan} ({pages} en {Transcription.Duree(chrono.Elapsed)})");
                        continue;
                    }

                    element.Marquer("lecture du son", Teintes.Signal);
                    TexteEtat.Text = aFaire.Count > 1 ? $"{rang + 1} / {aFaire.Count} · {element.Nom} · lecture du son" : $"{element.Nom} · lecture du son";
                    Barre.IsIndeterminate = true;
                    Ecrire($"{element.Nom}");
                    var duree = await _moteur.ExtraireLeSon(element.Chemin, wav, arret.Token);
                    element.Info = Transcription.Duree(duree);
                    Barre.IsIndeterminate = false;

                    if (aFaire.Count > 1)
                        Lecture.AppendText((Lecture.Text.Length > 0 ? "\r\n\r\n" : "") + $"— {element.Nom} —\r\n\r\n");
                    var r = rang;
                    Avancer(element, r, aFaire.Count, 0);
                    var morceaux = new List<Morceau>();
                    var langueEntendue = "";
                    await foreach (var morceau in _moteur.Transcrire(wav, Outils.CheminDuModele(modele), langue.Code,
                                       part => Dispatcher.InvokeAsync(() => { if (ReferenceEquals(_courant, element)) Avancer(element, r, aFaire.Count, part); }),
                                       code => langueEntendue = code,
                                       arret.Token))
                    {
                        Montrer(morceau, morceaux.LastOrDefault(), format);
                        morceaux.Add(morceau);
                    }

                    if (morceaux.Count == 0)
                    {
                        element.Fait = true;
                        element.Marquer("aucune parole", Teintes.Douce);
                        Ecrire("  aucune parole entendue, rien n'est écrit");
                        muets++;
                        continue;
                    }
                    var sortie = Transcription.CheminDeSortie(element.Chemin, format);
                    await File.WriteAllTextAsync(sortie, Transcription.MettreEnForme(morceaux, format), new UTF8Encoding(false), CancellationToken.None);
                    element.Sortie = sortie;
                    element.Fait = true;
                    element.Marquer("terminé", Teintes.Reussite);
                    _dernierFichier = sortie;
                    faits++;
                    var entendue = langue.Code == "auto" && langueEntendue.Length > 0 ? $" · {Transcription.NomDeLaLangue(langueEntendue)}" : "";
                    TexteResultat.Text = $"{Path.GetFileName(sortie)} · {Transcription.Duree(duree)} de son en {Transcription.Duree(chrono.Elapsed)}{entendue}";
                    Ecrire($"  écrit : {sortie} ({Transcription.Duree(duree)} de son en {Transcription.Duree(chrono.Elapsed)})");
                }
                catch (OperationCanceledException)
                {
                    element.Marquer("en attente", Teintes.Douce);
                    arrete = true;
                    break;
                }
                catch (EchecDeTranscription echec)
                {
                    element.Marquer("échec", Teintes.Alerte);
                    Ecrire("  " + echec.Message);
                    rates++;
                }
                catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
                {
                    element.Marquer("échec", Teintes.Alerte);
                    Ecrire("  " + erreur.Message);
                    rates++;
                }
                finally
                {
                    _courant = null;
                    Barre.IsIndeterminate = false;
                    try { File.Delete(wav); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }
        catch (OperationCanceledException)
        {
            arrete = true;
        }
        finally
        {
            _courant = null;
            _arret = null;
            arret.Dispose();
            Barre.IsIndeterminate = false;
            Barre.Value = 0;
            BarreDesTaches.ProgressState = TaskbarItemProgressState.None;
            ChangerLaPrecision(this, new RoutedEventArgs());
            Rafraichir();
        }
        if (_fermerApres)
        {
            Close();
            return;
        }

        TexteEtat.Text = arrete ? "Arrêté"
            : rates > 0 ? $"Terminé, {rates} en échec"
            : muets > 0 && faits == 0 ? "Terminé : rien à mettre par écrit (aucune parole, aucun texte)"
            : faits > 1 ? $"Terminé : {faits} textes écrits, chacun à côté de son fichier"
            : "Terminé";
        if (faits > 0) BoutonMontrer.Visibility = Visibility.Visible;
        if (faits > 1) TexteResultat.Text = $"{faits} textes écrits";
        // Un échec s'explique dans le journal, il s'ouvre donc de lui-même.
        if (rates > 0) Journal.Visibility = Visibility.Visible;
    }

    /// <summary>Ajoute un passage à la zone de lecture, dans l'esprit du format choisi.</summary>
    private void Montrer(Morceau morceau, Morceau? precedent, Format format)
    {
        LigneTexte.Visibility = Visibility.Visible;
        var bas = Lecture.VerticalOffset + Lecture.ViewportHeight >= Lecture.ExtentHeight - 4;
        if (format == Format.Texte)
        {
            var separation = precedent is null ? "" : morceau.Debut - precedent.Fin >= Transcription.Pause ? "\r\n\r\n" : " ";
            Lecture.AppendText(separation + morceau.Texte);
        }
        else
        {
            Lecture.AppendText($"[{Transcription.TempsCourt(morceau.Debut, morceau.Debut >= TimeSpan.FromHours(1))}]  {morceau.Texte}\r\n");
        }
        // On suit le texte qui s'écrit, sauf si l'on est remonté le relire.
        if (bas) Lecture.ScrollToEnd();
    }

    private async Task<bool> TelechargerLeModele(Modele modele, CancellationToken arret)
    {
        var total = Element.Lisible(modele.Taille);
        TexteEtat.Text = $"Téléchargement du modèle très précis ({total}, une seule fois)…";
        Ecrire($"Téléchargement de {modele.Fichier} ({total}) depuis {new Uri(modele.Adresse).Host}");
        BarreDesTaches.ProgressState = TaskbarItemProgressState.Normal;
        var avancement = new Progress<double>(part =>
        {
            Barre.Value = part * 100;
            BarreDesTaches.ProgressValue = part;
            TexteEtat.Text = $"Téléchargement du modèle très précis · {part * 100:0} % de {total}, une seule fois";
        });
        try
        {
            await Moteur.TelechargerLeModele(modele, Outils.CheminDuModele(modele), avancement, arret);
            Ecrire("  modèle téléchargé et vérifié");
            return true;
        }
        catch (EchecDeTranscription echec)
        {
            Ecrire("  " + echec.Message);
            TexteEtat.Text = "Le modèle très précis n'a pas pu être téléchargé. Le mode Rapide reste disponible.";
            Journal.Visibility = Visibility.Visible;
            return false;
        }
        catch (IOException erreur)
        {
            Ecrire("  " + erreur.Message);
            TexteEtat.Text = "Le modèle très précis n'a pas pu être enregistré. Le mode Rapide reste disponible.";
            Journal.Visibility = Visibility.Visible;
            return false;
        }
        finally
        {
            Barre.Value = 0;
        }
    }

    /// <summary>Avance la barre. <paramref name="part"/> va de 0 à 1 pour le fichier en cours.</summary>
    private void Avancer(Element element, int rang, int total, double part)
    {
        element.Marquer(part <= 0 ? "écoute" : $"{part * 100:0} %", Teintes.Signal);
        var ensemble = (rang + Math.Clamp(part, 0, 1)) / total;
        Barre.Value = ensemble * 100;
        TexteEtat.Text = total > 1 ? $"{rang + 1} / {total} · {element.Nom}" : element.Nom;
        BarreDesTaches.ProgressState = TaskbarItemProgressState.Normal;
        BarreDesTaches.ProgressValue = ensemble;
    }

    // --------------------------------------------------------- pied et sortie

    private async void CopierLeTexte(object sender, RoutedEventArgs e)
    {
        if (Lecture.Text.Length == 0) return;
        // Le presse-papiers peut être tenu un instant par un autre programme : on réessaie un peu.
        for (var essai = 0; essai < 5; essai++)
        {
            try
            {
                Clipboard.SetText(Lecture.Text.TrimEnd());
                BoutonCopier.Content = "Copié ✓";
                await Task.Delay(1800);
                BoutonCopier.Content = "_Copier le texte";
                return;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                await Task.Delay(100);
            }
        }
    }

    private void Ecrire(string ligne)
    {
        Journal.AppendText(ligne + Environment.NewLine);
        Journal.ScrollToEnd();
    }

    private void BasculerLeJournal(object sender, RoutedEventArgs e) =>
        Journal.Visibility = Journal.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void MontrerLeResultat(object sender, RoutedEventArgs e)
    {
        if (_dernierFichier is not { } fichier || !File.Exists(fichier)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fichier}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Win32Exception)
        {
            // L'explorateur n'a pas voulu s'ouvrir, le fichier reste là où il est.
        }
    }

    /// <summary>
    /// Fenêtre fermée en plein travail : la fermeture attend que le travail en cours soit arrêté, puis la fenêtre se
    /// ferme d'elle-même.
    /// </summary>
    private void FermerProprement(object? sender, CancelEventArgs e)
    {
        if (_arret is null)
        {
            _moteur?.Dispose();
            return;
        }
        e.Cancel = true;
        _fermerApres = true;
        TexteEtat.Text = "Arrêt avant fermeture…";
        _arret.Cancel();
    }
}
