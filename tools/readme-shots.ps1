<#
  Pictures of the application for README.md (docs\screenshots), in English, from a test build with a fresh catalog.
  Nothing of the user's own history is used. Takes about 4 minutes; the windows are drawn off the screen.
    tools\readme-shots.ps1 [-Work <folder>] [-Language en]
  An aggressive firewall blocks yt-dlp started from a new folder, so the tools of the installed SimpleTube are used through junctions when they are there.
#>
param([string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'simpletube-readme-shots'), [string]$Language = 'en',
      [string]$InstalledTools = (Join-Path $env:LOCALAPPDATA 'Programs\SimpleTube\tools'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'docs\screenshots'

if (Test-Path $Work) {
    # junctions first, so that nothing of the installed tools is deleted
    Get-ChildItem $Work -Recurse -Directory | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | ForEach-Object { [IO.Directory]::Delete($_.FullName) }
    [IO.Directory]::Delete($Work, $true)
}
& (Join-Path $root 'build.ps1') -Test -Package $Work -Tools (Join-Path $root 'programs') | Out-Null
foreach ($t in Get-ChildItem (Join-Path $Work 'tools\*\*') -Directory) {
    $installed = Join-Path $InstalledTools ($t.Parent.Name + '\' + $t.Name)
    if (Test-Path $installed) { [IO.Directory]::Delete($t.FullName, $true); New-Item -ItemType Junction -Path $t.FullName -Target $installed | Out-Null }
}
New-Item -ItemType Directory (Join-Path $Work 'data') | Out-Null
[IO.File]::WriteAllText((Join-Path $Work 'data\settings.json'), '{"language":"' + $Language + '","kids":1,"youngSearch":true}')

function Run($mode, $seconds) {
    $env:SIMPLETUBE_TEST = $mode
    $p = Start-Process (Join-Path $Work 'SimpleTube.exe') -WindowStyle Hidden -PassThru
    $end = (Get-Date).AddSeconds($seconds)
    do { Start-Sleep -Milliseconds 500; $running = @(Get-Process SimpleTube, PlayerApp -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Work\*" }) } while ($running.Count -and (Get-Date) -lt $end)
    if ($running.Count) { $running | Stop-Process -Force; throw "the test '$mode' did not end" }
}
Run 'empty' 300     # fills the catalog
Run 'look' 180      # draws the pages

New-Item -ItemType Directory $out -Force | Out-Null
Add-Type -AssemblyName System.Drawing
$jpg = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$q = New-Object Drawing.Imaging.EncoderParameters 1
$q.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 88L
$names = @{ 'window-new' = 'home-dark'; 'window-new-light' = 'home-light'; 'window-settings' = 'settings'; 'window-settings-playback' = 'settings-playback'; 'window-question' = 'kids-question'; 'window-pin' = 'pin'; 'window-search' = 'search' }
foreach ($k in $names.Keys) {
    $png = Join-Path $Work "data\$k.png"
    if (-not (Test-Path $png)) { Write-Warning "missing $k"; continue }
    $i = [Drawing.Image]::FromFile($png)
    $i.Save((Join-Path $out ($names[$k] + '.jpg')), $jpg, $q); $i.Dispose()
}
Get-Content (Join-Path $Work 'data\test.txt') -Encoding UTF8 | Select-String 'ERROR|first|catalog'
Get-ChildItem $out | Select-Object Name, Length
