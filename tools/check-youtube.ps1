<#
  Does SimpleTube still understand YouTube? Run daily by the scheduled issues check, and after changing Audience in src\app\Settings.cs.
    tools\check-youtube.ps1
  1. Audience detection (undocumented YouTube answer, the same request as Audience.Detect, with its client version read from Settings.cs):
     a video marked for kids, videos the restricted mode does not allow, an ordinary video. The modes Kids and Young depend on it.
  2. A search with yt-dlp returns videos (the yt-dlp of the installed SimpleTube, a firewall may block a copy from another folder).
  3. YouTube still offers H.264 (avc1) up to 720p or more: old graphics cards decode nothing else, so without it they would stutter.
     Checked on the pancakes video and the first videos of the search; one of them with H.264 at 720p+ is enough, the line shows the highest of each.
  4. The videos of the test of this computer (Videos in src\app\Benchmark.cs): tried in their order like the test does, until one loads
     with H.264 for 1080p. ERROR only when none does; when the first ones fail, the line says so (then put a working one first and release).
  Every line OK or ERROR; exit code = number of errors.
#>
param([string]$YtDlp = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$errors = 0
function Report($ok, $what) { if ($ok) { Write-Output "OK    $what" } else { Write-Output "ERROR $what"; $script:errors++ } }

$source = Get-Content (Join-Path $root 'src\app\Settings.cs') -Raw
$version = [regex]::Match($source, 'clientVersion\\":\\"([0-9.]+)').Groups[1].Value
Report ($version -ne '') "client version in Settings.cs: $version"

function Detect($id) {
    $body = '{"context":{"client":{"clientName":"WEB","clientVersion":"' + $version + '","hl":"en"},"user":{"enableSafetyMode":true}},"videoId":"' + $id + '"}'
    try { $t = (Invoke-WebRequest 'https://www.youtube.com/youtubei/v1/next?prettyPrint=false' -Method Post -ContentType 'application/json' -Body $body -UseBasicParsing -TimeoutSec 20).Content }
    catch { return 'failed: ' + $_.Exception.Message }
    if ($t -notmatch '"responseContext"') { return 'unexpected response' }
    if ($t -notmatch '"videoPrimaryInfoRenderer"') { return 'restricted' }
    if ($t -match 'YouTube Kids') { return 'kids' } else { return 'general' }
}
# the same samples as in Settings.cs; restricted ones may be deleted one day, so one of them is enough
$kids = [regex]::Matches([regex]::Match($source, 'samples = \{([^}]*)\}').Groups[1].Value, '"([\w-]{11})"') | ForEach-Object { $_.Groups[1].Value }
$k = @($kids | ForEach-Object { Detect $_ })
Report ($k -contains 'kids') ("marked for kids: " + (($kids | ForEach-Object -Begin { $i = 0 } -Process { "$_ " + $k[$i++] }) -join ', '))
$restricted = 'HcenAmrMXXE', 'PKRBGprP1Tw', 'RcpMyNLaxJs'
$r = @($restricted | ForEach-Object { Detect $_ })
Report ($r -contains 'restricted') ("not allowed in the restricted mode: " + (($restricted | ForEach-Object -Begin { $i = 0 } -Process { "$_ " + $r[$i++] }) -join ', '))
$g = Detect 'NCMKedZvnyI'
Report ($g -eq 'general') "ordinary video (pancakes): $g"

# Windows PowerShell turns any error output of yt-dlp into a stop with 'Stop'; its errors are reported as lines instead
$ErrorActionPreference = 'Continue'
if ($YtDlp -eq '') {
    $dir = Join-Path $env:LOCALAPPDATA 'Programs\SimpleTube\tools\yt-dlp'
    $v = Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue | Sort-Object { try { [version]$_.Name } catch { [version]'0.0' } } -Descending | Select-Object -First 1
    $YtDlp = if ($v) { Join-Path $v.FullName 'yt-dlp.exe' } else { Join-Path $root 'programs\yt-dlp\yt-dlp.exe' }
}
$out = & $YtDlp --ignore-config --flat-playlist --no-warnings --print '%(id)s' 'ytsearch10:nature documentary' 2>&1
$ids = @($out | Where-Object { "$_" -match '^[\w-]{11}$' })
Report ($ids.Count -ge 5) ("yt-dlp search: $($ids.Count) videos" + $(if ($ids.Count -lt 5) { ' | ' + (($out | Select-Object -First 2) -join ' ') } else { '' }))

# H.264 for old graphics cards: the highest avc1 video of a few ordinary videos
$deno = Get-ChildItem (Join-Path (Split-Path (Split-Path $YtDlp -Parent) -Parent | Split-Path -Parent) 'deno') -Recurse -Filter deno.exe -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $deno) { $deno = Get-ChildItem (Join-Path $root 'programs\deno') -Recurse -Filter deno.exe -ErrorAction SilentlyContinue | Select-Object -First 1 }
$js = if ($deno) { @('--js-runtimes', "deno:$($deno.FullName)") } else { @() }
# the video formats in SDR (HDR ones look gray without HDR on the screen): codec -> the highest picture, $null with the error when it does not load
function Formats($id) {
    $out = @(& $YtDlp --ignore-config --no-warnings @js --print '%(formats.:.{vcodec,height,fps,dynamic_range})j' "https://www.youtube.com/watch?v=$id" 2>&1 | ForEach-Object { "$_" })
    $json = $out | Where-Object { $_ -match '^\[' } | Select-Object -First 1
    if (-not $json) { return @{ error = (($out | Where-Object { $_ -match 'ERROR' } | Select-Object -First 1) -replace '^ERROR: ', '') } }
    $best = @{}
    foreach ($f in ($json | ConvertFrom-Json)) {
        $c = "$($f.vcodec)".Split('.')[0]
        if ($c -notin 'avc1', 'vp09', 'av01' -or -not $f.height -or ($f.dynamic_range -and $f.dynamic_range -ne 'SDR')) { continue }
        if (-not $best[$c] -or $f.height -gt $best[$c].height) { $best[$c] = @{ height = [int]$f.height; fps = [int]$f.fps } }
    }
    return @{ best = $best }
}
function Describe($f) { if ($f.error) { 'not available: ' + $f.error } else { ($f.best.Keys | Sort-Object | ForEach-Object { "$_ $($f.best[$_].height)p$($f.best[$_].fps)" }) -join ' ' } }

$h264 = foreach ($id in @('NCMKedZvnyI') + @($ids | Select-Object -First 2)) {
    $f = Formats $id
    "$id $(if ($f.error) { 'not available' } elseif ($f.best['avc1']) { "$($f.best['avc1'].height)p" } else { 'none' })"
}
Report (@($h264 | Where-Object { $_ -match ' (\d+)p$' -and [int]$Matches[1] -ge 720 }).Count -ge 1) ("H.264 for old graphics cards: " + ($h264 -join ', '))

# the test of this computer: its videos in their order, like the test itself, until one loads with H.264 for 1080p (804 lines in wide films)
$bench = Get-Content (Join-Path $root 'src\app\Benchmark.cs') -Raw
$list = @([regex]::Matches([regex]::Match($bench, 'Videos = \{([^}]*)\}').Groups[1].Value, '"([\w-]{11})"') | ForEach-Object { $_.Groups[1].Value })
$tried = @(); $good = $null
foreach ($id in $list) {
    $f = Formats $id
    $tried += "$id $(Describe $f)"
    if ($f.best -and $f.best['avc1'] -and $f.best['avc1'].height -ge 756) { $good = $id; break }
}
Report ($good -ne $null) ("test of this computer: " + $(if ($good) { "video $([array]::IndexOf($list, $good) + 1) of $($list.Count) plays" } else { "none of $($list.Count) videos plays" }) + " | " + ($tried -join '; '))
exit $errors
