# Draws app.ico: a RAM stick on its way up, about to hit. The plate is the one of the sister apps, Sys-Torming and Rec-Koning.
# ASCII only. Run again only when the drawing changes.
#   -To <file>          the icon                        -Preview <file.png>  also pictures of the largest and the smallest size
#   -Web <folder>       the icon for web pages          -Tiles <folder>      tiles for the Store package
param([string]$To = (Join-Path $PSScriptRoot 'app.ico'), [string]$Preview, [string]$Web, [string]$Tiles)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

# The icon in the middle of a picture of $w by $h, taking up a share of its height
function Get-Frame([int]$w, [int]$h = $w, [double]$share = 1) {
    $n = [math]::Round([math]::Min($w, $h) * $share)
    # small sizes get a bolder drawing, so that it stays clear
    $small = $n -le 24
    $plate = 'M 8,8 L 198,8 248,58 248,248 58,248 8,198 Z'
    # lying flat here: it is tilted below. The gap in the pins is what every stick has
    $board = if ($small) { 'M 18,78 L 238,78 238,152 18,152 Z' } else { 'M 28,92 L 40,80 216,80 228,92 228,146 28,146 Z' }
    $chips = if ($small) { @(@(46, 100, 46, 30), @(105, 100, 46, 30), @(164, 100, 46, 30)) } else { @(@(51, 96, 40, 32), @(108, 96, 40, 32), @(165, 96, 40, 32)) }
    $pins = if ($small) { 18, 74, 130, 210 } else { 32, 53, 74, 95, 116, 158, 179, 200 }
    $wide = if ($small) { 28 } else { 14 }
    $foot = if ($small) { 186 } else { 176 }
    $v = New-Object Windows.Media.DrawingVisual
    $d = $v.RenderOpen()
    $d.PushTransform((New-Object Windows.Media.TranslateTransform ([math]::Floor(($w - $n) / 2)), ([math]::Floor(($h - $n) / 2))))
    $d.PushTransform((New-Object Windows.Media.ScaleTransform ($n / 256), ($n / 256)))
    $ink = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#160A05'))
    $hot = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#FF5A26'))
    $d.DrawGeometry($hot, $null, [Windows.Media.Geometry]::Parse($plate))
    $d.PushTransform((New-Object Windows.Media.RotateTransform -45, 128, 128))
    $d.DrawGeometry($ink, $null, [Windows.Media.Geometry]::Parse($board))
    foreach ($c in $chips) { $d.DrawRectangle($hot, $null, (New-Object Windows.Rect $c[0], $c[1], $c[2], $c[3])) }
    foreach ($x in $pins) { $d.DrawRectangle($ink, $null, (New-Object Windows.Rect $x, 144, $wide, ($foot - 144))) }
    $d.Close()
    $b = New-Object Windows.Media.Imaging.RenderTargetBitmap $w, $h, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $b.Render($v)
    , $b
}

function Get-Png($b) {
    $e = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
    $m = New-Object IO.MemoryStream
    $e.Save($m)
    , $m.ToArray()
}

# 32-bit picture, upside down, followed by an empty mask: what every part of Windows can read
function Get-Bmp($b) {
    $n = $b.PixelWidth
    $c = New-Object Windows.Media.Imaging.FormatConvertedBitmap $b, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
    $px = New-Object byte[] ($n * $n * 4)
    $c.CopyPixels($px, $n * 4, 0)
    $m = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $m
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32)
    1..6 | ForEach-Object { $w.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { $w.Write($px, $y * $n * 4, $n * 4) }
    $w.Write((New-Object byte[] ([int]([math]::Ceiling($n / 32) * 4) * $n)))
    , $m.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$parts = @{}
foreach ($n in $sizes) { $f = Get-Frame $n; $parts[$n] = if ($n -eq 256) { Get-Png $f } else { Get-Bmp $f } }
$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
foreach ($n in $sizes) {
    $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]$parts[$n].Length); $w.Write([int]$at)
    $at += $parts[$n].Length
}
foreach ($n in $sizes) { $w.Write([byte[]]$parts[$n]) }
[IO.File]::WriteAllBytes($To, $out.ToArray())
if ($Preview) { [IO.File]::WriteAllBytes($Preview, (Get-Png (Get-Frame 256))); [IO.File]::WriteAllBytes("$Preview.16.png", (Get-Png (Get-Frame 16))) }
if ($Web) { foreach ($n in 64, 180, 512) { [IO.File]::WriteAllBytes((Join-Path $Web "icon-$n.png"), (Get-Png (Get-Frame $n))) } }
if ($Tiles) {
    New-Item -ItemType Directory -Force $Tiles | Out-Null
    foreach ($t in @('Square44x44Logo', 44, 44, .92), @('Square150x150Logo', 150, 150, .56), @('Wide310x150Logo', 310, 150, .56), @('StoreLogo', 50, 50, .92)) {
        [IO.File]::WriteAllBytes((Join-Path $Tiles "$($t[0]).png"), (Get-Png (Get-Frame $t[1] $t[2] $t[3])))
        foreach ($s in 100, 125, 150, 200, 400) { [IO.File]::WriteAllBytes((Join-Path $Tiles "$($t[0]).scale-$s.png"), (Get-Png (Get-Frame ([math]::Round($t[1] * $s / 100)) ([math]::Round($t[2] * $s / 100)) $t[3]))) }
    }
    foreach ($n in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) { foreach ($form in '', '_altform-unplated', '_altform-lightunplated') { [IO.File]::WriteAllBytes((Join-Path $Tiles "Square44x44Logo.targetsize-$n$form.png"), (Get-Png (Get-Frame $n))) } }
}
"drew $To"
