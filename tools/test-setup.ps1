<#
  Tests the installer of a test build, hidden, in %TEMP%\simpletube-test\setup:
    tools\test-setup.ps1
  - picture of the installer window: setup.png (the choices, the start with Windows row)
  - the same as an old installer: setup-newer.png tells about the newer release on GitHub
  - silent installations with --autostart=maximized / minimized / tray and without it:
    the Run value SimpleTubeTest (with --tray --autostart) and "startup" in data\settings.json
  - silent removal: the Run value is gone
  Prints OK / ERROR lines; the exit code is the number of errors.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $env:TEMP 'simpletube-test\setup'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $work | Out-Null
& (Join-Path $root 'build.ps1') -Test -Release (Join-Path $work 'release') -Tools (Join-Path $root 'programs') | Out-Null
$setup = Get-ChildItem (Join-Path $work 'release') -Filter '*-setup.exe' | Select-Object -First 1 -ExpandProperty FullName
$env:SIMPLETUBE_SETUP = Join-Path $work 'target'
New-Item -ItemType Directory -Force -Path $env:SIMPLETUBE_SETUP | Out-Null
$errors = 0
function Check($name, $ok, $detail) { if ($ok) { "OK     $name  $detail" } else { "ERROR  $name  $detail"; $script:errors++ } }
function Run($exe, $arguments) { (Start-Process $exe $arguments -WindowStyle Hidden -Wait -PassThru).ExitCode }
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function RunValue { (Get-ItemProperty $runKey -Name SimpleTubeTest -ErrorAction SilentlyContinue).SimpleTubeTest }
$settings = Join-Path $env:SIMPLETUBE_SETUP 'Programs\SimpleTube\data\settings.json'

Check 'picture' ((Run $setup '--screenshot') -eq 0 -and (Test-Path (Join-Path $env:SIMPLETUBE_SETUP 'setup.png'))) (Join-Path $env:SIMPLETUBE_SETUP 'setup.png')
# as an old installer: the newer release on GitHub is told above the choices (needs the internet)
$env:SIMPLETUBE_SETUP_VERSION = '0.1.0'
Check 'newer version told' ((Run $setup '--screenshot --newer') -eq 0 -and (Test-Path (Join-Path $env:SIMPLETUBE_SETUP 'setup-newer.png'))) (Join-Path $env:SIMPLETUBE_SETUP 'setup-newer.png')
Remove-Item Env:SIMPLETUBE_SETUP_VERSION
foreach ($s in 'maximized', 'minimized', 'tray') {
    $arg = if ($s -eq 'tray') { '--silent --autostart' } else { "--silent --autostart=$s" }
    $code = Run $setup $arg
    $startup = if (Test-Path $settings) { (Get-Content $settings -Raw | ConvertFrom-Json).startup } else { '' }
    Check "install $s" ($code -eq 0 -and (RunValue) -like '*--tray --autostart' -and $startup -eq $s) "exit $code, Run: $(RunValue), startup: $startup"
}
$code = Run $setup '--silent'
Check 'install without start' ($code -eq 0 -and -not (RunValue)) "exit $code, Run: $(RunValue)"
Run $setup '--silent --autostart' | Out-Null
$code = Run (Join-Path $env:SIMPLETUBE_SETUP 'Programs\SimpleTube\uninstall.exe') '--silent'
Check 'removal' ($code -eq 0 -and -not (RunValue)) "exit $code, Run: $(RunValue)"
exit $errors
