<#
  Puts the same part of several pictures next to each other, enlarged, for comparing states of the look in one picture.
    tools\side-by-side.ps1 -Out compare.png -Crop 1250,680,116,88 -Zoom 3 a.jpg b.jpg c.jpg
  Crop is x,y,width,height in the original pictures; without it the whole pictures are used.
#>
param([Parameter(Mandatory)][string]$Out, [string]$Crop, [double]$Zoom = 1, [Parameter(Mandatory, ValueFromRemainingArguments)][string[]]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$images = $Pictures | ForEach-Object { [Drawing.Image]::FromFile([IO.Path]::GetFullPath($_)) }
$src = if ($Crop) { $c = [int[]]($Crop -split ","); New-Object Drawing.Rectangle $c[0], $c[1], $c[2], $c[3] } else { New-Object Drawing.Rectangle 0, 0, $images[0].Width, $images[0].Height }
$w = [int]($src.Width * $Zoom); $h = [int]($src.Height * $Zoom); $gap = 10
$bmp = New-Object Drawing.Bitmap (($w + $gap) * $images.Count - $gap), $h
$g = [Drawing.Graphics]::FromImage($bmp)
$g.Clear([Drawing.Color]::White); $g.InterpolationMode = 'HighQualityBicubic'
for ($i = 0; $i -lt $images.Count; $i++) { $g.DrawImage($images[$i], (New-Object Drawing.Rectangle ($i * ($w + $gap)), 0, $w, $h), $src, 'Pixel') }
$g.Dispose(); $images | ForEach-Object { $_.Dispose() }
$bmp.Save([IO.Path]::GetFullPath($Out)); $bmp.Dispose()
Write-Output ([IO.Path]::GetFullPath($Out))
