<#
  Picture of the controls of the player (files\player.lua) without opening a window, for checking their look.
  tools\render-player.ps1 -Out picture.png [-Volume 50] [-Keys 'DOWN UP'] [-Background frame.jpg]
  Keys are mpv key names pressed after the start (DOWN/UP = volume, LEFT/RIGHT = seek).
  Background is a picture shown instead of the test pattern, Title, Length and Position (seconds) are those of the pretended video (for README pictures).
  -Failed <reason> [-Language cs]: the screen shown when the clicked video does not load (reasons: why_of in player.lua), texts from files\languages.txt.
  -Next 'title|channel;title|channel;…' [-Language cs]: the screen while the next video of the queue loads (the first one, the ones after it);
     its pictures are drawn as gray rectangles.
#>
param([Parameter(Mandatory)][string]$Out, [int]$Volume = 50, [string]$Keys = '', [string]$Background = '', [string]$Title = '', [int]$Length = 0, [int]$Position = 0, [string]$Accent = '', [string]$Failed = '', [string]$Next = '', [string]$Language = 'en')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$mpv = Join-Path $root 'programs\mpv\mpv.exe'
$Out = [IO.Path]::GetFullPath($Out)
$ass = [IO.Path]::ChangeExtension($Out, '.ass')
$opts = "render-out=$ass,render-keys=$Keys,render-length=$Length,render-position=$Position,render-player=$((Join-Path $root 'files\player.lua') -replace '\\','/')"
if ($Accent) { $opts += ",player-accent=$Accent" }      # BBGGRR, as the application passes it
$a = '--no-config', '--vo=null', '--ao=null', "--volume=$Volume", "--force-media-title=$Title", "--script=$(Join-Path $PSScriptRoot 'render-player.lua')", "--script-opts=$opts", 'av://lavfi:testsrc2=s=1366x768:d=30'
$t = @{}; $in = $false
foreach ($l in Get-Content (Join-Path $root 'files\languages.txt') -Encoding UTF8)
{
    if ($l -match '^\[(.+)\]$') { $in = $Matches[1] -eq $Language; continue }
    if ($in -and $l -match '^([\w-]+) = (.*)$') { $t[$Matches[1]] = $Matches[2] }
}
if ($Next)
{
    # the queue as the application writes it (pictures 480x270, the clicked video first), two short files: the second is the next video
    $queue = [IO.Path]::ChangeExtension($Out, '.queue.txt'); $ids = 'first', 'next', 'third', 'fourth', 'fifth'; $i = 0
    $lines = foreach ($v in ('clicked|;' + $Next) -split ';') { $p = $v -split '\|'; "$($ids[$i])`t$($p[0])`t$($p[1])`tpicture$i.bgra`t480`t270"; $i++ }
    [IO.File]::WriteAllLines($queue, [string[]]$lines)
    $a = $a[0..($a.Count - 2)] + "--script-opts-append=render-next=yes" + "--script-opts-append=player-queue=$queue" + "--script-opts-append=player-next=$($t['next-video'])" +
        "--script-opts-append=player-stop=$($t['next-stop'])" + "--script-opts-append=player-then=$($t['next-then'])" + "--script-opts-append=player-noads=$($t['no-ads'])" +
        'av://lavfi:testsrc2=s=1366x768:d=0.2' + 'av://lavfi:testsrc2=s=1366x768:d=30'
}
if ($Failed)
{
    # a file that cannot be opened, with the texts of the application
    $a = $a[0..($a.Count - 2)] + "--script-opts-append=render-failed=yes" + "--script-opts-append=player-cannot-play=$($t['cannot-play'])" + "--script-opts-append=player-back=$($t['click-back'])" +
        "--script-opts-append=player-why-other=$($t["why-$Failed"])" + 'C:\missing\video.mp4'
}
$a = $a | ForEach-Object { '"' + $_ + '"' }
$p = Start-Process $mpv $a -WindowStyle Hidden -PassThru
if (-not $p.WaitForExit(30000)) { $p.Kill(); throw 'mpv did not end' }
if (-not (Test-Path $ass)) { throw 'player.lua drew nothing' }
# the drawing is put on a frame by libass of ffmpeg in mpv
$f = ($ass -replace '\\', '/') -replace ':', '\:'
$source = if ($Background) { [IO.Path]::GetFullPath($Background) } else { 'av://lavfi:testsrc2=s=1366x768:d=1' }
$b = '--no-config', '--ao=null', '--vo=image', "--vo-image-outdir=$([IO.Path]::GetDirectoryName($Out))", '--frames=1', "--vf=lavfi=[scale=1366:768,subtitles='$f']", $source | ForEach-Object { '"' + $_ + '"' }
$img = Join-Path ([IO.Path]::GetDirectoryName($Out)) '00000001.jpg'
if (Test-Path $img) { Remove-Item $img }
# with the filter mpv does not always end after the frame, so it is stopped when the picture is there
$p = Start-Process $mpv $b -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 300 -and -not $p.HasExited -and -not (Test-Path $img); $i++) { Start-Sleep -Milliseconds 100 }
Start-Sleep -Milliseconds 300
if (-not $p.HasExited) { $p.Kill() }
if (-not (Test-Path $img)) { throw 'no picture' }
Move-Item $img $Out -Force
Write-Output $Out
