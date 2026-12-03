# Dessine l'icône de Transcribe Everything et l'écrit dans icone.ico, en plusieurs tailles.
# Même famille que Download, Compress, Convert et Clean Everything : carré graphite, filet d'un pixel, signe blanc,
# un seul ambre. Deux signes au choix (03/12/2026, idées de Dorian) :
#   lunettes : une monture blanche, les verres en ambre. L'appli lit le son pour toi.
#   oreille  : une oreille blanche vue de profil, son creux en ambre. L'appli écoute.
# Les lunettes restent lisibles en 16 pixels, l'oreille y devient une tache : les lunettes sont le signe par défaut.
# À relancer seulement si on veut changer le dessin.  pwsh -File creer-icone.ps1 [-Signe lunettes|oreille] [-Apercu fichier.png]
param([ValidateSet('lunettes', 'oreille')][string]$Signe = 'lunettes', [string]$Apercu)
Add-Type -AssemblyName System.Drawing

$graphite = [System.Drawing.Color]::FromArgb(255, 20, 20, 20)
$ambre = [System.Drawing.Color]::FromArgb(255, 255, 176, 0)

# Les dessins en 16 et 24 pixels, sans lissage (un trait réduit bave à ces tailles) : chaque pixel prend la couleur
# majoritaire du carré de 4 × 4 qui lui correspond dans le dessin quatre fois plus grand.
function New-ImagePetite([int]$taille) {
    $grand = [System.Drawing.Bitmap]::FromStream([System.IO.MemoryStream]::new((New-ImagePng (4 * $taille) -Brut)))
    $image = [System.Drawing.Bitmap]::new($taille, $taille)
    for ($y = 0; $y -lt $taille; $y++) {
        for ($x = 0; $x -lt $taille; $x++) {
            $blancs = 0; $ors = 0
            for ($dy = 0; $dy -lt 4; $dy++) {
                for ($dx = 0; $dx -lt 4; $dx++) {
                    $p = $grand.GetPixel(4 * $x + $dx, 4 * $y + $dy)
                    if ($p.R -gt 200 -and $p.G -gt 200 -and $p.B -gt 200) { $blancs++ }
                    elseif ($p.R -gt 200 -and $p.B -lt 100) { $ors++ }
                }
            }
            # Un pixel partagé entre la monture et le verre prend la couleur la plus présente des deux.
            $couleur = if ($blancs -ge 6) { [System.Drawing.Color]::White } elseif ($ors -ge 7) { $ambre }
                       elseif ($blancs + $ors -ge 8) { if ($blancs -ge $ors) { [System.Drawing.Color]::White } else { $ambre } }
                       else { $graphite }
            $image.SetPixel($x, $y, $couleur)
        }
    }
    $grand.Dispose()
    $flux = [System.IO.MemoryStream]::new()
    $image.Save($flux, [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    return , $flux.ToArray()
}

function New-ImagePng([int]$taille, [switch]$Brut) {
    if ($taille -le 24 -and -not $Brut) { return , (New-ImagePetite $taille) }
    $image = [System.Drawing.Bitmap]::new($taille, $taille)
    $g = [System.Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $u = $taille / 64.0   # grille de 64

    $rayon = 3 * $u
    $bord = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $c = $taille - 2 * $rayon
    $bord.AddArc(0, 0, 2 * $rayon, 2 * $rayon, 180, 90)
    $bord.AddArc($c, 0, 2 * $rayon, 2 * $rayon, 270, 90)
    $bord.AddArc($c, $c, 2 * $rayon, 2 * $rayon, 0, 90)
    $bord.AddArc(0, $c, 2 * $rayon, 2 * $rayon, 90, 90)
    $bord.CloseFigure()
    $g.FillPath([System.Drawing.SolidBrush]::new($graphite), $bord)
    $g.DrawPath([System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(255, 58, 58, 58), 1), $bord)

    $blanc = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $or = [System.Drawing.SolidBrush]::new($ambre)
    function Rect($pinceau, [double]$x, [double]$y, [double]$l, [double]$h) {
        $g.FillRectangle($pinceau, [single]($x * $u), [single]($y * $u), [single]($l * $u), [single]($h * $u))
    }
    function Trait($couleur, [double]$epaisseur) {
        $stylo = [System.Drawing.Pen]::new($couleur, [single]($epaisseur * $u))
        $stylo.StartCap = 'Flat'; $stylo.EndCap = 'Flat'; $stylo.LineJoin = 'Miter'
        return $stylo
    }

    if ($Signe -eq 'lunettes') {
        # Deux verres carrés aux angles à peine adoucis, un pont, les deux branches qui partent vers l'arrière.
        Rect $blanc 6 22 24 22          # cadre du verre gauche
        Rect $blanc 34 22 24 22         # cadre du verre droit
        Rect $or 11 27 14 12            # verre gauche
        Rect $or 39 27 14 12            # verre droit
        Rect $blanc 28 26 8 5           # le pont
        Rect $blanc 2 22 6 5            # branche gauche
        Rect $blanc 56 22 6 5           # branche droite
    }
    else {
        # L'oreille droite vue de profil : le bord (hélix) en un grand arc qui finit sur le lobe, le creux en ambre.
        $bordure = [System.Drawing.Drawing2D.GraphicsPath]::new()
        # Arc de centre (32, 25), rayons 16 et 18, de 160° à 50° en passant par le haut, puis le lobe vers le bas.
        $bordure.AddArc([single](16 * $u), [single](7 * $u), [single](32 * $u), [single](36 * $u), 160, 250)
        $bordure.AddBezier([single](42.3 * $u), [single](38.8 * $u), [single](38.3 * $u), [single](42.8 * $u),
                           [single](39 * $u), [single](54 * $u), [single](27 * $u), [single](54 * $u))
        $stylo = Trait ([System.Drawing.Color]::White) 8
        $stylo.LineJoin = 'Round'
        $g.DrawPath($stylo, $bordure)
        $creux = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $creux.AddArc([single](25 * $u), [single](16 * $u), [single](14 * $u), [single](15 * $u), 190, 210)
        $creux.AddLine([single](37.4 * $u), [single](28.3 * $u), [single](31 * $u), [single](38 * $u))
        $stylo = Trait $ambre 6
        $stylo.LineJoin = 'Round'
        $g.DrawPath($stylo, $creux)
    }
    $g.Dispose()
    $flux = [System.IO.MemoryStream]::new()
    $image.Save($flux, [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    return , $flux.ToArray()
}

if ($Apercu) {
    $planche = [System.Drawing.Bitmap]::new(520, 280)
    $g = [System.Drawing.Graphics]::FromImage($planche)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 60, 60, 60))
    $x = 12
    foreach ($t in 256, 64, 48, 32, 24, 16) {
        $img = [System.Drawing.Image]::FromStream([System.IO.MemoryStream]::new((New-ImagePng $t)))
        $g.DrawImage($img, $x, 12, $t, $t); $x += $t + 12; $img.Dispose()
    }
    # Le 16 et le 24 grossis, pour juger les pixels
    foreach ($t in 16, 24) {
        $img = [System.Drawing.Image]::FromStream([System.IO.MemoryStream]::new((New-ImagePng $t)))
        $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
        $g.DrawImage($img, ($(if ($t -eq 16) { 280 } else { 400 })), 120, 112, 112); $img.Dispose()
    }
    $g.Dispose(); $planche.Save($Apercu, [System.Drawing.Imaging.ImageFormat]::Png); $planche.Dispose()
    "Aperçu écrit : $Apercu"
    return
}

$tailles = 16, 24, 32, 48, 64, 256
$images = foreach ($t in $tailles) { , (New-ImagePng $t) }
$sortie = [System.IO.MemoryStream]::new()
$w = [System.IO.BinaryWriter]::new($sortie)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$tailles.Count)
$position = 6 + 16 * $tailles.Count
for ($i = 0; $i -lt $tailles.Count; $i++) {
    $octet = if ($tailles[$i] -ge 256) { 0 } else { $tailles[$i] }
    $w.Write([byte]$octet); $w.Write([byte]$octet); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$position)
    $position += $images[$i].Length
}
foreach ($image in $images) { $w.Write($image) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icone.ico'), $sortie.ToArray())
"icone.ico écrit ($Signe), $($sortie.Length) octets"
