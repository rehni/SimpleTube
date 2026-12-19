<#
  Draws the four modes as the red buttons of Settings (style Pill in MainWindow.xaml), side by side, for README:
    tools\make-mode-pills.ps1        writes docs\modes.png (twice the size, shown at half width)
  Run it again after a change of the color, the shape or the names (mode-kids, mode-young, mode-senior, mode-all in [en] of files\languages.txt).
#>
param([string[]]$Names = @('Unrestricted', 'Kids', 'Young', 'Senior'), [double]$Scale = 2)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$red = [Drawing.ColorTranslator]::FromHtml('#E0122F')      # c.accent in Theme.cs
# as in the style Pill: corner radius 10, padding 17 x 7, Segoe UI Semibold 16; a wider gap than in Settings
$font = New-Object Drawing.Font 'Segoe UI Semibold', (16 * $Scale), ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$padX = 17 * $Scale; $padY = 7 * $Scale; $radius = 10 * $Scale; $gap = 12 * $Scale

$measure = New-Object Drawing.Bitmap 1, 1
$mg = [Drawing.Graphics]::FromImage($measure)
$format = [Drawing.StringFormat]::GenericTypographic
$sizes = $Names | ForEach-Object { $mg.MeasureString($_, $font, 1000, $format) }
$mg.Dispose(); $measure.Dispose()
$height = [Math]::Ceiling($font.GetHeight() + 2 * $padY)
$widths = $sizes | ForEach-Object { [Math]::Ceiling($_.Width + 2 * $padX) }
$total = ($widths | Measure-Object -Sum).Sum + $gap * ($Names.Count - 1)

$b = New-Object Drawing.Bitmap ([int]$total + 2), ([int]$height + 2), ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [Drawing.Graphics]::FromImage($b)
$g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([Drawing.Color]::Transparent)
$brush = New-Object Drawing.SolidBrush $red
$x = 1.0
for ($i = 0; $i -lt $Names.Count; $i++) {
    $w = $widths[$i]; $d = 2 * $radius
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, 1, $d, $d, 180, 90); $p.AddArc($x + $w - $d, 1, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, 1 + $height - $d, $d, $d, 0, 90); $p.AddArc($x, 1 + $height - $d, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath($brush, $p)
    $g.DrawString($Names[$i], $font, [Drawing.Brushes]::White, ($x + ($w - $sizes[$i].Width) / 2), (1 + ($height - $font.GetHeight()) / 2), $format)
    $x += $w + $gap
}
$g.Dispose()
$out = Join-Path $root 'docs\modes.png'
$b.Save($out, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
Write-Output "$out  $([int]$total + 2) x $([int]$height + 2)"
