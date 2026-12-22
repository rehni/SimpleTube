# Runs one test mode of the test build (src\app\Test.cs) in its own folder, hidden, and prints its results.
#   tools\test-mode.ps1 -Mode updatecheck     the button "Check for a new version" (picture window-update-check.png)
#   tools\test-mode.ps1 -Mode restartmin      the same minimized: quietly, no question, back minimized
#   tools\test-mode.ps1 -Mode empty -Settings '{"language":"cs","kids":1}'   an empty catalog fills up (data\refresh.log, catalog-*.json)
#   tools\test-mode.ps1 -Mode stalestatus     an update status from before the start does not ask again
#   tools\test-mode.ps1 -Mode settingslook    pictures of the settings, dark and light, every accent color (window-accent-*.png) and the tabs (window-tab-*.png)
#   tools\test-mode.ps1 -Mode autostart -Settings '{"startup":"minimized"}'   started by Windows: maximized, minimized or tray as in the settings
#   tools\test-mode.ps1 -Mode search -Settings '{"language":"cs"}'   the search box on the New page, suggestions, clearing, Back, the tabs of the Overview (window-suggest.png, window-overview-*.png)
#   tools\test-mode.ps1 -Mode kidssearch -Settings '{"language":"cs","kids":2}'   the search box in Kids (queries in SIMPLETUBE_QUERIES, separated by ;)
#   tools\test-mode.ps1 -Mode allowchannel -Settings '{"language":"cs","kids":2}'   a channel allowed by a parent in Kids appears in the search (query in SIMPLETUBE_QUERIES, default lego)
#   tools\test-mode.ps1 -Mode feedback   the report for the developer (data\report.txt); sent only with SIMPLETUBE_FEEDBACK_URL
#   tools\test-mode.ps1 -Mode interests -Settings '{"kids":3}'   learning from searches (Interests.cs)
#   tools\test-mode.ps1 -Mode signin   the YouTube sign-in window; with SIMPLETUBE_WEBVIEW_PROFILE (a WebView2 profile signed in to Google) it signs in by itself
#   tools\test-mode.ps1 -Mode benchmark -Seconds 600   the real test of this computer with YouTube (Benchmark.cs); SIMPLETUBE_MPV='--fs=no --geometry=640x360+20+20 --focus-on=never --ontop=no' keeps the player small and off the keyboard
#   tools\test-mode.ps1 -Mode feedback -Data <folder>   with a catalog and history.json of that folder: the report lists the first 60 videos the New page offers
#   tools\test-mode.ps1 -Mode firststart -Settings '{"language":"cs","kids":2}'   the first start in a mode the installer chose opens Settings > Limits (window-first-start.png)
#   tools\test-mode.ps1 -Mode refresh -Data <folder with catalog-cs.json>   one real refresh of a full catalog, it asks YouTube (run it seldom)
#   tools\test-mode.ps1 -Mode restart         countdown, restart with the window and the launcher's "updating" window (window-restarting.png)
# The tools are linked from the installed SimpleTube and the test build connects through curl.exe, so the firewall does not ask (CLAUDE.md).
param([Parameter(Mandatory)][string]$Mode, [string]$Work = "$env:TEMP\simpletube-test\mode", [string]$Language = 'cs', [string]$Settings = '', [int]$Seconds = 180, [string]$Data = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
function Stop-Mine { for ($k = 0; $k -lt 10; $k++) { $r = @(Get-Process SimpleTube, PlayerApp -ErrorAction SilentlyContinue | ? { $_.Path -like "$Work\*" }); if (!$r.Count) { return }; $r | Stop-Process -Force; Start-Sleep 1 } }
if (Test-Path $Work) {
    Stop-Mine
    Get-ChildItem $Work -Recurse -Directory | ? { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | % { [IO.Directory]::Delete($_.FullName) }
    [IO.Directory]::Delete($Work, $true)
}
& "$root\build.ps1" -Test -Package $Work -Tools "$root\programs" | Out-Null
foreach ($t in Get-ChildItem (Join-Path $Work 'tools\*\*') -Directory) {
    $i = Join-Path "$env:LOCALAPPDATA\Programs\SimpleTube\tools" ($t.Parent.Name + '\' + $t.Name)
    if (Test-Path $i) { [IO.Directory]::Delete($t.FullName, $true); New-Item -ItemType Junction -Path $t.FullName -Target $i | Out-Null }
}
# only the update check needs the internet: elsewhere updates are off (no repository), so the firewall asks nothing
if ($Mode -ne 'updatecheck') { Get-ChildItem "$Work\app\*\component.json" | % { $j = Get-Content $_ -Raw | ConvertFrom-Json; $j.repository = ''; [IO.File]::WriteAllText($_.FullName, ($j | ConvertTo-Json)) } }
New-Item -ItemType Directory "$Work\data" | Out-Null
if (!$Settings) { $Settings = "{`"language`":`"$Language`"}" }
[IO.File]::WriteAllText("$Work\data\settings.json", $Settings)
# -Data <folder>: its files (a catalog, history.json...) go into data\ first; catalogs get the time of now, so no refresh starts
if ($Data) { Copy-Item "$Data\*" "$Work\data" -Recurse -Force; Get-ChildItem "$Work\data\catalog-*.json" | % { $_.LastWriteTime = Get-Date } }
if ($Mode -eq 'stalestatus') { New-Item -ItemType Directory "$Work\data\updates" -Force | Out-Null; [IO.File]::WriteAllText("$Work\data\updates\status.txt", 'ready') }
$env:SIMPLETUBE_TEST = $Mode
if ($Mode -eq 'autostart') { Start-Process "$Work\SimpleTube.exe" -ArgumentList '--tray', '--autostart' -WindowStyle Hidden | Out-Null }
else { Start-Process "$Work\SimpleTube.exe" -WindowStyle Hidden | Out-Null }
$end = (Get-Date).AddSeconds($Seconds)
# restart: the test build restarts again and again, so it ends after the second start; other modes end by themselves
do {
    Start-Sleep 1
    $starts = if (Test-Path "$Work\data\test.txt") { @(Select-String -Path "$Work\data\test.txt" -Pattern 'version ').Count } else { 0 }
    $running = @(Get-Process SimpleTube, PlayerApp -ErrorAction SilentlyContinue | ? { $_.Path -like "$Work\*" }).Count
} while ((Get-Date) -lt $end -and $running -and !($Mode -like 'restart*' -and $starts -ge 2))
if ($Mode -like 'restart*') { Start-Sleep 3 } elseif ($running) { 'TIMEOUT' }
Stop-Mine
Get-Content "$Work\data\test.txt" -Encoding UTF8
Get-Content "$Work\data\updates.log" -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 6
Get-ChildItem "$Work\data\*.png" | % { 'picture: ' + $_.FullName }
