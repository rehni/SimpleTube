<#
  New versions of yt-dlp, mpv and deno: run daily by the scheduled issues check.
    tools\check-tools.ps1
  - installed SimpleTube (%LOCALAPPDATA%\Programs\SimpleTube\tools): which versions it uses now. yt-dlp updates itself there (yt-dlp -U in Refresh.cs),
    mpv and deno change with our releases. A changed program is a new file for a firewall, which then asks about it once more.
  - programs\ of the project and the newest official releases on GitHub (yt-dlp/yt-dlp, mpv-player/mpv, denoland/deno):
    a newer release can go into programs\ before the next SimpleTube release.
  Lines: CHANGED (installed program changed since the last run: expect a firewall question), NEWER (newer official release than programs\), OK.
  The versions seen last time are kept in programs\seen-versions.json (outside Git). Exit code 0 always: this is information, not an error.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$installed = Join-Path $env:LOCALAPPDATA 'Programs\SimpleTube\tools'
$seenFile = Join-Path $root 'programs\seen-versions.json'
$seen = @{}
if (Test-Path $seenFile) { (Get-Content $seenFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $seen[$_.Name] = $_.Value } }

function Version($exe, $name) {
    if (-not $exe -or -not (Test-Path $exe)) { return '' }
    $out = & $exe --version 2>$null | Select-Object -First 1
    $m = [regex]::Match("$out", '\d+(\.\d+)+')
    if ($m.Success) { $m.Value } else { '' }
}
function Exe($dir, $file) {
    if (-not (Test-Path $dir)) { return $null }
    Get-ChildItem $dir -Recurse -Filter $file -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
function Latest($repo) {
    try { $tag = (Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers @{ 'User-Agent' = 'simpletube-check' } -TimeoutSec 20).tag_name }
    catch { return '' }
    $m = [regex]::Match("$tag", '\d+(\.\d+)+'); if ($m.Success) { $m.Value } else { '' }
}
function Newer($a, $b) {
    # is version a newer than b (numbers compared one by one; 2026.12.12 or 0.42.0)
    $x = $a -split '\.' | ForEach-Object { [int]$_ }; $y = $b -split '\.' | ForEach-Object { [int]$_ }
    for ($i = 0; $i -lt [Math]::Max($x.Count, $y.Count); $i++) {
        $p = if ($i -lt $x.Count) { $x[$i] } else { 0 }; $q = if ($i -lt $y.Count) { $y[$i] } else { 0 }
        if ($p -ne $q) { return $p -gt $q }
    }
    $false
}

$tools = @(
    @{ name = 'yt-dlp'; file = 'yt-dlp.exe'; repo = 'yt-dlp/yt-dlp' },
    @{ name = 'mpv'; file = 'mpv.exe'; repo = 'mpv-player/mpv' },
    @{ name = 'deno'; file = 'deno.exe'; repo = 'denoland/deno' }
)
foreach ($t in $tools) {
    $now = Version (Exe (Join-Path $installed $t.name) $t.file) $t.name
    $was = $seen[$t.name]
    if ($now -and $was -and $now -ne $was) { Write-Output "CHANGED $($t.name) in the installed SimpleTube: $was -> $now (a firewall may ask about it once)" }
    elseif ($now) { Write-Output "OK      $($t.name) installed: $now" }
    else { Write-Output "OK      $($t.name) installed: not found" }
    if ($now) { $seen[$t.name] = $now }

    $project = Version (Join-Path $root "programs\$($t.name)\$($t.file)") $t.name
    $latest = Latest $t.repo
    if ($latest -and $project -and (Newer $latest $project)) { Write-Output "NEWER   $($t.name) $latest released (programs\ has $project): for the next SimpleTube release" }
    elseif ($latest) { Write-Output "OK      $($t.name) programs\ $project, newest release $latest" }
    else { Write-Output "OK      $($t.name) programs\ $project, newest release not found (GitHub did not answer)" }
}
New-Item -ItemType Directory -Force -Path (Split-Path $seenFile) | Out-Null
[IO.File]::WriteAllText($seenFile, ($seen | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
exit 0
