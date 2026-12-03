# Télécharge le modèle de reconnaissance vocale que l'exécutable embarque (Charge\Charge.csproj le prend dans modeles\).
# Il pèse environ 190 Mo, trop pour le dépôt git (100 Mo au plus par fichier) : il reste hors dépôt (.gitignore).
# À lancer une fois avant la première construction.  pwsh -File preparer-modele.ps1
$ErrorActionPreference = 'Stop'
$dossier = Join-Path $PSScriptRoot 'modeles'
New-Item -ItemType Directory -Force $dossier | Out-Null

# Le modèle « small » de Whisper (OpenAI, licence MIT), converti et quantifié par le projet whisper.cpp.
$nom = 'ggml-small-q5_1.bin'
$adresse = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/$nom"
# Empreinte SHA-256 relevée le 03/12/2026 au premier téléchargement : un fichier différent est refusé.
$empreinte = 'ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb'

$cible = Join-Path $dossier $nom
if (-not (Test-Path $cible)) {
    "Téléchargement de $nom…"
    Invoke-WebRequest $adresse -OutFile "$cible.partiel"
    Move-Item "$cible.partiel" $cible -Force
}
$lue = (Get-FileHash $cible -Algorithm SHA256).Hash.ToLowerInvariant()
if ($empreinte -and $lue -ne $empreinte) {
    Remove-Item $cible
    throw "Le modèle téléchargé ne correspond pas à celui attendu (empreinte $lue)."
}
"$nom prêt ($([math]::Round((Get-Item $cible).Length / 1MB)) Mo, SHA-256 $lue)"
