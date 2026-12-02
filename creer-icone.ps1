# Dessine l'icône de Compress Everything et l'écrit dans icone.ico, en plusieurs tailles.
# Même famille que Download Everything : carré graphite, filet d'un pixel, signe blanc à angles vifs, un seul ambre.
# Le signe : deux pistons, l'un descend, l'autre monte, et entre leurs plateaux un fichier écrasé, en ambre.
# L'ambre est le fichier lui-même, c'est lui que l'appli traite.
# À relancer seulement si on veut changer le dessin.  pwsh -File creer-icone.ps1 [-Apercu fichier.png]
param([string]$Apercu)
Add-Type -AssemblyName System.Drawing

$graphite = [System.Drawing.Color]::FromArgb(255, 20, 20, 20)
$ambre = [System.Drawing.Color]::FromArgb(255, 255, 176, 0)

# Le dessin en 16 pixels, posé pixel par pixel (sans lissage, un trait réduit bave à cette taille).
# Rangées : 1-3 tige haute, 4-5 plateau haut, 7-8 fichier, 10-11 plateau bas, 12-14 tige basse.
function New-ImagePng16 {
    $image = [System.Drawing.Bitmap]::new(16, 16)
    $g = [System.Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'None'
    $g.Clear($graphite)
    $blanc = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    foreach ($r in (7,1,2,3), (2,4,12,2), (2,10,12,2), (7,12,2,3)) { $g.FillRectangle($blanc, $r[0], $r[1], $r[2], $r[3]) }
    $g.FillRectangle([System.Drawing.SolidBrush]::new($ambre), 4, 7, 8, 2)
    $g.Dispose()
    $flux = [System.IO.MemoryStream]::new()
    $image.Save($flux, [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    return , $flux.ToArray()
}

function New-ImagePng([int]$taille) {
    if ($taille -eq 16) { return , (New-ImagePng16) }
    $image = [System.Drawing.Bitmap]::new($taille, $taille)
    $g = [System.Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $u = $taille / 64.0   # grille de 64, en multiples de 4 pour tomber sur des pixels entiers

    # Fond graphite aux angles presque nets, et le filet des fenêtres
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
    function Rect($x, $y, $l, $h) { $g.FillRectangle($blanc, [single]($x * $u), [single]($y * $u), [single]($l * $u), [single]($h * $u)) }
    Rect 28 4 8 12      # tige du piston haut
    Rect 8 16 48 8      # plateau haut
    Rect 8 40 48 8      # plateau bas
    Rect 28 48 8 12     # tige du piston bas

    # Le fichier écrasé : un rectangle ambre au coin replié en haut à droite, plus large que haut.
    $p = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(14 * $u, 28 * $u),
        [System.Drawing.PointF]::new(44 * $u, 28 * $u),
        [System.Drawing.PointF]::new(50 * $u, 32 * $u),
        [System.Drawing.PointF]::new(50 * $u, 36 * $u),
        [System.Drawing.PointF]::new(14 * $u, 36 * $u))
    $g.FillPolygon([System.Drawing.SolidBrush]::new($ambre), $p)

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
"icone.ico écrit, $($sortie.Length) octets"
