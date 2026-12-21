<#
  How would the videos of a search be sorted into the modes? For tuning topics (search, search-young… in files\languages.txt).
    tools\probe-topic.ps1 -Query "česká pohádka celý film" [-Count 15]
  For each video: length in minutes, YouTube's audience (kids = made for kids, general = allowed by the restricted mode,
  restricted = not allowed), channel and title. Kids mode keeps "kids", Young keeps "kids" and "general" (and its word filters).
  Uses the same undocumented YouTube request as Audience in src\app\Settings.cs and the yt-dlp of the installed SimpleTube.
#>
param([Parameter(Mandatory)][string]$Query, [int]$Count = 15)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot -Parent
$source = Get-Content (Join-Path $root 'src\app\Settings.cs') -Raw
$version = [regex]::Match($source, 'clientVersion\\":\\"([0-9.]+)').Groups[1].Value
function Detect($id) {
    $body = '{"context":{"client":{"clientName":"WEB","clientVersion":"' + $version + '","hl":"en"},"user":{"enableSafetyMode":true}},"videoId":"' + $id + '"}'
    try { $t = (Invoke-WebRequest 'https://www.youtube.com/youtubei/v1/next?prettyPrint=false' -Method Post -ContentType 'application/json; charset=utf-8' -Body $body -UseBasicParsing -TimeoutSec 20).Content }
    catch { return 'failed' }
    if ($t -notmatch '"videoPrimaryInfoRenderer"') { return 'restricted' }
    if ($t -match 'YouTube Kids') { 'kids' } else { 'general' }
}
$dir = Join-Path $env:LOCALAPPDATA 'Programs\SimpleTube\tools\yt-dlp'
$v = Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue | Sort-Object { try { [version]$_.Name } catch { [version]'0.0' } } -Descending | Select-Object -First 1
$ytdlp = if ($v) { Join-Path $v.FullName 'yt-dlp.exe' } else { Join-Path $root 'programs\yt-dlp\yt-dlp.exe' }
$lines = & $ytdlp --ignore-config --flat-playlist --no-warnings --encoding utf-8 --print "%(id)s`t%(duration)s`t%(channel)s`t%(title)s" "ytsearch$($Count):$Query" 2>$null
$counts = @{}
foreach ($l in $lines) {
    $c = "$l" -split "`t", 4
    if ($c.Count -lt 4 -or $c[0].Length -ne 11) { continue }
    $min = if ($c[1] -match '^[\d.]+$') { [int]([double]$c[1] / 60) } else { 0 }
    $a = Detect $c[0]; $counts[$a] = 1 + [int]$counts[$a]
    '{0,4} min  {1,-10} {2}  |  {3}' -f $min, $a, $c[2], $c[3]
}
"--- " + (($counts.GetEnumerator() | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ', ')
