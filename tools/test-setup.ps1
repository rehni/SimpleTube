<#
  Tests the installer of a test build, hidden, in %TEMP%\simpletube-test\setup. It downloads from a test release on the disk (file:///), not from GitHub:
    tools\test-setup.ps1
  - the test release is version 1.1 and lists the older 1.0 and 0.25 (releases.json, their portable zips); 0.25 only with --all-versions
  - pictures: setup-loading.png (before the versions are known), setup.png (the choices of setup-choices.json), setup-offline.png (no connection, "Waiting for the internet connection"), setup-older.png (1.0 chosen, the note under it), the lists setup-list-language.png,
    setup-list-version.png and setup-list-kids.png (who is watching)
  - silent installations with --autostart=maximized / minimized / tray and without it:
    the Run value SimpleTubeTest (with --tray --autostart) and "startup" in data\settings.json
  - an installation over an installed one keeps the tools it has (no download) and the data
  - --set=kids:2 writes "kids": 2 into data\settings.json, a later installation keeps it
  - --version=1.0 stays on it, --version=0.25 only with --all-versions (data\updates\hold.txt), the newest one removes the hold
  - silent removal by uninstall.exe: the Run value is gone
  Prints OK / ERROR lines; the exit code is the number of errors.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:TEMP 'simpletube-test\setup'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $work | Out-Null
$release = Join-Path $work 'release'
& (Join-Path $root 'build.ps1') -Test -Version 1.1.0 -Release $release -Tools (Join-Path $root 'programs') | Out-Null
$setup = Join-Path $release 'SimpleTube-setup.exe'
# an older release: its portable zip and the list of releases as GitHub gives it
$source = 'file:///' + ($release -replace '\\', '/')
Move-Item (Join-Path $release 'SimpleTube-1.1-portable.zip') (Join-Path $release 'SimpleTube-1.0-portable.zip')
Copy-Item (Join-Path $release 'SimpleTube-1.0-portable.zip') (Join-Path $release 'SimpleTube-0.25-portable.zip')
function Asset($name) { $f = Get-Item (Join-Path $release $name); (@{ name = $f.Name; browser_download_url = "$source/$($f.Name)"; size = $f.Length }) }
$list = @(@{ tag_name = 'v1.1'; draft = $false; prerelease = $false; assets = @() },
          @{ tag_name = 'v1.0'; draft = $false; prerelease = $false; assets = @(Asset 'SimpleTube-1.0-portable.zip') },
          @{ tag_name = 'v0.25'; draft = $false; prerelease = $false; assets = @(Asset 'SimpleTube-0.25-portable.zip') },
          @{ tag_name = 'v0.15'; draft = $false; prerelease = $false; assets = @() })
[IO.File]::WriteAllText((Join-Path $release 'releases.json'), (ConvertTo-Json $list -Depth 5))
$env:SIMPLETUBE_SETUP_SOURCE = $source
$env:SIMPLETUBE_SETUP = Join-Path $work 'target'
New-Item -ItemType Directory -Force -Path $env:SIMPLETUBE_SETUP | Out-Null
$errors = 0
function Check($name, $ok, $detail) { if ($ok) { "OK     $name  $detail" } else { "ERROR  $name  $detail"; $script:errors++ } }
function Run($exe, $arguments) { (Start-Process $exe $arguments -WindowStyle Hidden -Wait -PassThru).ExitCode }
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function RunValue { (Get-ItemProperty $runKey -Name SimpleTubeTest -ErrorAction SilentlyContinue).SimpleTubeTest }
$installed = Join-Path $env:SIMPLETUBE_SETUP 'Programs\SimpleTube'
$settings = Join-Path $installed 'data\settings.json'
$hold = Join-Path $installed 'data\updates\hold.txt'
$errorFile = Join-Path $env:TEMP 'simpletube-setup-error.txt'
Remove-Item $errorFile -ErrorAction SilentlyContinue

$loading = Join-Path $env:SIMPLETUBE_SETUP 'setup-loading.png'
Check 'picture while loading' ((Run $setup '--screenshot --loading') -eq 0 -and (Test-Path $loading)) $loading
Check 'picture' ((Run $setup '--screenshot') -eq 0 -and (Test-Path (Join-Path $env:SIMPLETUBE_SETUP 'setup.png'))) (Join-Path $env:SIMPLETUBE_SETUP 'setup.png')
$fills = Join-Path $env:SIMPLETUBE_SETUP 'fills.txt'; Remove-Item $fills -ErrorAction SilentlyContinue
$code = Run $setup '--window-test'; $built = if (Test-Path $fills) { [int](Get-Content $fills) } else { -1 }
Check 'window built once after loading, not again and again' ($code -eq 0 -and $built -ge 1 -and $built -le 2) "exit $code, built $built times in 8 s"
$pictures = 'setup-older.png', 'setup-list-language.png', 'setup-list-version.png', 'setup-list-kids.png' | ForEach-Object { Join-Path $env:SIMPLETUBE_SETUP $_ }
Check 'pictures of the choices' ((Run $setup '--screenshot --versions') -eq 0 -and @($pictures | Where-Object { Test-Path $_ }).Count -eq 4) ($pictures -join ', ')
# without a connection the window says it waits for it
$env:SIMPLETUBE_SETUP_SOURCE = 'file:///C:/nonexistent-simpletube-source'
$offline = Join-Path $env:SIMPLETUBE_SETUP 'setup-offline.png'
Check 'picture without a connection' ((Run $setup '--screenshot') -eq 0 -and (Test-Path $offline)) $offline
$env:SIMPLETUBE_SETUP_SOURCE = $source
foreach ($s in 'maximized', 'minimized', 'tray') {
    $arg = if ($s -eq 'tray') { '--silent --autostart' } else { "--silent --autostart=$s" }
    $code = Run $setup $arg
    $startup = if (Test-Path $settings) { (Get-Content $settings -Raw | ConvertFrom-Json).startup } else { '' }
    Check "install $s" ($code -eq 0 -and (RunValue) -like '*--tray --autostart' -and $startup -eq $s) "exit $code, Run: $(RunValue), startup: $startup"
}
$files = 'SimpleTube.exe', 'uninstall.exe', 'app\1.1.0\PlayerApp.exe', 'tools\mpv', 'tools\yt-dlp', 'tools\deno' | Where-Object { -not (Test-Path (Join-Path $installed $_)) }
Check 'installed files' ($files.Count -eq 0) "missing: $($files -join ', ')"
# over the installation: the tools stay as they are, the data too
$mpv = Get-ChildItem (Join-Path $installed 'tools\mpv') -Directory | Select-Object -First 1
$before = $mpv.CreationTime; [IO.File]::WriteAllText((Join-Path $installed 'data\mine.txt'), 'kept')
$sw = [Diagnostics.Stopwatch]::StartNew(); $code = Run $setup '--silent'; $sw.Stop()
$after = (Get-Item $mpv.FullName -ErrorAction SilentlyContinue).CreationTime
Check 'install without start' ($code -eq 0 -and -not (RunValue)) "exit $code, Run: $(RunValue)"
Check 'over an installation: tools kept, data kept' ($after -eq $before -and (Test-Path (Join-Path $installed 'data\mine.txt'))) "mpv $($mpv.Name) $before -> $after, $([int]$sw.Elapsed.TotalSeconds) s"
# a choice of setup-choices.json, written into the settings of the application and kept by a later installation
$code = Run $setup '--silent --set=kids:2'
$kids = if (Test-Path $settings) { (Get-Content $settings -Raw | ConvertFrom-Json).kids } else { $null }
Check 'choice written (--set=kids:2)' ($code -eq 0 -and $kids -eq 2 -and $kids -is [int]) "exit $code, kids: $kids"
# an older version stays, the newest removes the hold
$code = Run $setup '--silent --version=1.0'
$held = if (Test-Path $hold) { (Get-Content $hold -Raw).Trim() } else { '' }
Check 'older version held' ($code -eq 0 -and $held -eq '1.0.0') "exit $code, hold.txt: $held"
# a trial version 0.x is not offered after 1.0, only with --all-versions
$code = Run $setup '--silent --version=0.25'
Check 'version 0.x not offered after 1.0' ($code -ne 0) "exit $code"
$code = Run $setup '--silent --version=0.25 --all-versions'
$held = if (Test-Path $hold) { (Get-Content $hold -Raw).Trim() } else { '' }
Check 'version 0.x with --all-versions' ($code -eq 0 -and $held -eq '0.25.0') "exit $code, hold.txt: $held"
Remove-Item $errorFile -ErrorAction SilentlyContinue
$code = Run $setup '--silent --autostart'
Check 'newest removes the hold' ($code -eq 0 -and -not (Test-Path $hold)) "exit $code"
$kids = (Get-Content $settings -Raw | ConvertFrom-Json).kids
Check 'choice kept by a later installation' ($kids -eq 2) "kids: $kids"
$code = Run (Join-Path $installed 'uninstall.exe') '--silent'
Check 'removal' ($code -eq 0 -and -not (RunValue) -and -not (Test-Path (Join-Path $installed 'SimpleTube.exe'))) "exit $code, Run: $(RunValue)"
if (Test-Path $errorFile) { Get-Content $errorFile | Select-Object -First 5 }
exit $errors
