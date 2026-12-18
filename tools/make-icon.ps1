<#
  Draws the icon of the program: the red circle with a white triangle from the header of the window (MainWindow.xaml).
    tools\make-icon.ps1        writes src\app.ico (16 to 256 pixels) and docs\icon.png (512 pixels, for README)
  Run it again after a change of the color or the shape.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$red = [Drawing.ColorTranslator]::FromHtml('#E0122F')      # c.accent in Theme.cs

function New-Picture([int]$size) {
    $b = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([Drawing.Color]::Transparent)
    # in the header: circle 34, triangle 12 x 14 with a left margin of 3
    $k = $size / 34.0
    $g.FillEllipse((New-Object Drawing.SolidBrush $red), 0, 0, $size - 1, $size - 1)
    $x = (34 - 12) / 2.0 + 1.5; $y = (34 - 14) / 2.0
    $pts = [Drawing.PointF[]]@((New-Object Drawing.PointF ($x * $k), ($y * $k)), (New-Object Drawing.PointF (($x + 12) * $k), (($y + 7) * $k)), (New-Object Drawing.PointF ($x * $k), (($y + 14) * $k)))
    $g.FillPolygon([Drawing.Brushes]::White, $pts)
    $g.Dispose()
    $b
}
function Get-Png($bitmap) { $m = New-Object IO.MemoryStream; $bitmap.Save($m, [Drawing.Imaging.ImageFormat]::Png); return ,$m.ToArray() }
# small sizes as a bitmap: System.Drawing.Icon (tray, window of mpv) does not read PNG in icons
function Get-Dib($bitmap) {
    $n = $bitmap.Width; $m = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $m
    $w.Write([uint32]40); $w.Write([int32]$n); $w.Write([int32](2 * $n)); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]0); $w.Write([uint32]0); $w.Write([int32]0); $w.Write([int32]0); $w.Write([uint32]0); $w.Write([uint32]0)
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $c = $bitmap.GetPixel($x, $y); $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A) } }
    $w.Write((New-Object byte[] ([Math]::Ceiling($n / 32.0) * 4 * $n)))      # mask, unused with 32 bits
    return ,$m.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = New-Object Collections.Generic.List[byte[]]
foreach ($s in $sizes) { $p = New-Picture $s; $images.Add([byte[]]$(if ($s -ge 256) { Get-Png $p } else { Get-Dib $p })) }
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($p in $images) { $w.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $root 'src\app.ico'), $out.ToArray())

New-Item -ItemType Directory -Force -Path (Join-Path $root 'docs') | Out-Null
(New-Picture 512).Save((Join-Path $root 'docs\icon.png'), [Drawing.Imaging.ImageFormat]::Png)
Write-Output 'Written: src\app.ico, docs\icon.png'
