# Transcribe Everything

Le petit frère de Download, Compress, Convert et Clean Everything : **on glisse une vidéo, un vocal ou l'enregistrement
d'une réunion, et ce qui s'y dit arrive par écrit**, en texte ou en sous-titres. Et avec **Scan**, la même chose
pour ce qui est écrit : une photo d'affiche, une capture d'écran ou un PDF scanné donnent leur texte.
Tout se passe sur le PC : rien ne part sur Internet, pas de compte, pas d'abonnement, pas de limite de durée.
Un seul `.exe` (Windows 10 et 11), sans installation : .NET, ffmpeg, whisper.cpp et le modèle de reconnaissance
voyagent dedans.
© Dorian BOYER. Créé le 03/12/2026 dans l'atelier d'applis.

![La fenêtre, après la transcription d'une réunion](captures/fenetre.png)

## S'en servir

**Télécharger l'exe** : page [Releases](https://github.com/Abrupt69/transcribe-everything/releases/latest), fichier
`TranscribeEverything.exe`. On le lance, c'est tout (rien à installer, rien à compiler).

1. Glisser des vidéos ou des sons sur la fenêtre (un dossier entier marche aussi), ou directement sur l'icône de l'exe.
   Vidéos MP4, MKV, MOV, WebM, AVI… sons MP3, M4A, WAV, FLAC, et les vocaux WhatsApp (OPUS, OGG).
2. Choisir la **langue** (Automatique la reconnaît toute seule), le **format** et la **précision**.
3. **Transcrire.** Le texte s'écrit au fur et à mesure dans la fenêtre, d'où on peut le **copier**. Il est aussi
   enregistré à côté de l'original, du même nom : `Réunion.mp4` donne `Réunion.txt`. Un texte déjà là n'est jamais
   écrasé, le nouveau devient `Réunion (2).txt`.

| Format | Ce qui ressort |
|---|---|
| **Texte** | le texte seul, en paragraphes (un silence d'une seconde et demie ouvre un paragraphe), `.txt` |
| **Avec les temps** | chaque phrase précédée du moment où elle est dite, `[12:34] …`, `.txt` |
| **Sous-titres** | `.srt`, que VLC et les lecteurs vidéo affichent d'eux-mêmes quand il porte le nom de la vidéo |
| **WebVTT** | `.vtt`, les sous-titres du web (YouTube, sites, navigateurs) |

| Précision | Modèle | Vitesse mesurée (portable i7, 6 fils) |
|---|---|---|
| **Rapide** | Whisper *small*, livré dans l'exe | 2 min de son en 22 s, environ 5 fois plus vite que le son |
| **Très précis** | Whisper *large-v3-turbo*, 548 Mo, téléchargé une fois au premier usage | 2 min de son en 2 min 55 s |

Le mode Très précis vaut la peine pour les noms propres, les accents, le bruit de fond et les voix qui se coupent la
parole. À l'essai du 03/12/2026, sur la même phrase, le rapide a entendu « le chat adore sur le canapé » et le très
précis « le chat dort sur le canapé ».

### Scan : le texte des images et des PDF

![Scan d'une affiche et d'une facture en PDF](captures/scan.png)

On glisse dans la même liste des **photos** (JPEG, PNG, HEIC, WebP…), des **captures d'écran** ou des **PDF scannés** :
ils y apparaissent marqués IMAGE ou PDF, et **Transcrire** écrit leur texte à côté, en `.txt` (`Facture.pdf` donne
`Facture.txt`). Un PDF de plusieurs pages est lu page par page, chaque page annoncée (« — Page 2 — »). Les
paragraphes de la page sont gardés. Une photo de téléphone prise de travers est remise droite, une petite capture
d'écran est agrandie avant d'être lue. Le format choisi ne compte pas pour un scan : c'est toujours du texte simple.

La lecture est celle de Windows, sur ce PC, en une seconde environ par page. Elle lit le texte imprimé ou affiché ;
l'écriture à la main passe mal. La **langue** choisie sert aussi ici : Windows lit les langues installées sur le PC
(ici le français et l'anglais) ; pour une autre, ou en Automatique, il prend la langue de Windows.

## Bon à savoir

- La première ouverture prend un instant : l'exe pose ses outils dans `%LOCALAPPDATA%\Transcribe Everything`
  (environ 370 Mo, une seule fois). Le modèle très précis s'y ajoute s'il est demandé.
- Le calcul se fait sur le processeur, pas sur la carte graphique : ça marche sur tous les PC, sans rien installer.
- Les passages que Whisper invente parfois sur un silence ou une musique (« Sous-titres réalisés par la communauté
  d'Amara.org », « … ») sont écartés.
- Whisper ne sépare pas les voix : il écrit ce qui se dit, pas qui le dit.

## Pour le développeur

```powershell
pwsh -File preparer-modele.ps1          # une fois : télécharge le modèle small (190 Mo) dans modeles\, empreinte vérifiée
dotnet test tests                       # 66 tests, dont 11 en vrai : ffmpeg, whisper.cpp, la lecture de Windows, un téléchargement local
..\..\outils\construire.ps1 . -Nom TranscribeEverything -Version 1.1.0   # l'exe dans ..\..\sorties\TranscribeEverything\app
pwsh -File creer-icone.ps1 [-Signe lunettes|oreille] [-Apercu apercu.png]   # redessine icone.ico
```

- `Transcription.cs` : quels fichiers sont lus, où va le texte, sa mise en forme (texte, temps, SRT, VTT), les arguments
  de ffmpeg, les deux modèles et leurs empreintes. `Moteur.cs` : ffmpeg, Whisper.net, le téléchargement vérifié du
  modèle très précis. Aucun des deux ne connaît la fenêtre, d'où les tests. La parole des tests vient de la voix de
  synthèse française de Windows (`System.Speech`), et le téléchargement s'essaie contre un petit serveur local.
- `Scan.cs` : la lecture des images et des PDF (OCR de Windows), et la remise en page des lignes lues. Ses tests lisent
  pour de vrai une image dessinée par WPF et un PDF de deux pages écrit à la main.
- `Outils.cs` + `Charge\` : ffmpeg (pris chez Download Everything, `%LOCALAPPDATA%\Download Everything`), les quatre
  bibliothèques de whisper.cpp (paquet `Whisper.net.Runtime`) et le modèle small sont embarqués à la compilation, et
  déposés au premier lancement dans `%LOCALAPPDATA%\Transcribe Everything` (`runtimes\win-x64\` pour whisper.cpp).
  `TRANSCRIBE_EVERYTHING_DOSSIER` remplace ce dossier pour les essais.
- La fenêtre reprend tels quels les styles du « panneau avant » de la famille.

### Décisions (03/12/2026)

- **Whisper.net 1.9.1 (whisper.cpp) plutôt que Python et WhisperX** (l'outil Transcription du PC IA) : un exe .NET
  autonome, sans Python à embarquer. WhisperX sait séparer les voix, mais pèserait des Go.
- **Les bibliothèques de whisper.cpp sont déposées dans le profil**, pas laissées dans l'exe : le chargeur de
  Whisper.net cherche `runtimes\win-x64\whisper.dll` à côté du chemin qu'on lui donne (`RuntimeOptions.LibraryPath`),
  ce qu'un exe en un seul fichier ne lui offre pas.
- **Le processeur seul** (`RuntimeLibrary.Cpu`) : CUDA ou Vulkan ajouteraient des centaines de Mo pour un gain que
  peu de PC auraient. Un processeur sans AVX (avant 2011) n'est pas pris en charge.
- **Le modèle small quantifié (q5_1) est embarqué**, le large-v3-turbo (q5_0) se télécharge à la demande depuis le
  dépôt du projet whisper.cpp sur Hugging Face, vérifié par sa taille et son empreinte SHA-256. Les modèles sont hors du
  dépôt git (plus de 100 Mo).
- **Le logo** : des lunettes (une monture blanche, les verres en ambre), qui restent lisibles en 16 pixels. L'oreille,
  l'autre idée, est gardée dans `creer-icone.ps1 -Signe oreille` : en petit, elle ressemble à un point d'interrogation.
  Aperçus des deux dans `captures\`.
- **Scan entre dans Transcribe** (1.1.0, demande de Dorian : « c'est un scan to transcribe ») plutôt que de devenir un
  outil à part : même liste, même bouton, même texte à côté de l'original. La lecture est celle de Windows
  (`Windows.Media.Ocr`) et les PDF sont dessinés par `Windows.Data.Pdf` à 300 points par pouce : rien à télécharger,
  l'exe ne prend que 6 Mo (les liaisons vers Windows, d'où la cible `net10.0-windows10.0.19041.0`). Tesseract ou
  PaddleOCR liraient un peu mieux l'écriture difficile, mais ajouteraient des dizaines de Mo de modèles par langue.

## Licence

Le code de Transcribe Everything est sous **licence MIT** (voir `LICENSE`), libre et open source.

## Licences des outils embarqués

whisper.cpp et Whisper.net (MIT), les modèles Whisper d'OpenAI (MIT, convertis par le projet whisper.cpp), ffmpeg
(LGPL/GPL selon la compilation, celle de Download Everything, licence dans l'exe). Ni ffmpeg ni les modèles ne sont
dans ce dépôt : ils sont pris sur le poste au moment de compiler.
