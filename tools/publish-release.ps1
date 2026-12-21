<#
  Builds the version from files\component.json and publishes it on GitHub (repository from component.json):
    - release v<shown> with only SimpleTube-setup.exe and SimpleTube-<shown>-portable.zip (shown: 0.13 for 0.13.0)
      SimpleTube-setup.exe downloads what it installs, so the file of the previous release is kept while the hash of its sources
      (about.txt inside it) is the same: browsers and SmartScreen trust a file that many people downloaded
    - release "updates" (prerelease) with update.json, setup-choices.json (what the installer window offers) and the zips of the components, replaced each time
  tools\publish-release.ps1 [-Notes "text"]
  Needs gh (GitHub CLI) logged in. Commit and push the code first.
#>
param([string]$Notes = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$about = [IO.File]::ReadAllText((Join-Path $root 'files\component.json')) | ConvertFrom-Json
$version = $about.version; $repo = $about.repository
$shown = $version -replace '\.0$', ''      # users see two numbers (0.13), as build.ps1 names the files
if (-not $repo) { throw 'repository is empty in files\component.json' }
$gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
if (-not $gh) { $gh = Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages\GitHub.cli_Microsoft.Winget.Source_8wekyb3d8bbwe\bin\gh.exe' }

$out = Join-Path $root "release\$version"
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
& (Join-Path $root 'build.ps1') -Release $out -Tools (Join-Path $root 'programs')
if (-not $?) { throw 'build failed' }

$setup = "$out\SimpleTube-setup.exe"
function SetupHash($file) {
    $a = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $s = $a.GetManifestResourceStream('about.txt'); if (-not $s) { return '' }
    ((New-Object IO.StreamReader $s).ReadToEnd() -split "`n")[1].Trim()
}
$previous = Join-Path $out 'previous'
# a release before 0.20 has no such file: gh then writes an error, which must not stop this script
$ErrorActionPreference = 'Continue'
& $gh release download --repo $repo --pattern 'SimpleTube-setup.exe' --dir $previous 2>$null
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -eq 0 -and (Test-Path "$previous\SimpleTube-setup.exe") -and (SetupHash "$previous\SimpleTube-setup.exe") -eq (SetupHash $setup)) {
    Copy-Item "$previous\SimpleTube-setup.exe" $setup -Force
    Write-Output 'SimpleTube-setup.exe: the same as in the previous release'
} else { Write-Output 'SimpleTube-setup.exe: new' }
$visible = $setup, "$out\SimpleTube-$shown-portable.zip"
$updates = @("$out\update.json", "$out\setup-choices.json") + (Get-ChildItem -LiteralPath $out -Filter *.zip | Where-Object { $_.Name -notlike 'SimpleTube-*' } | ForEach-Object FullName)

if (-not $Notes) { $Notes = "SimpleTube $shown" }
# through a file: Windows PowerShell splits an argument with quotes inside
$notesFile = Join-Path $env:TEMP 'simpletube-release-notes.txt'
[IO.File]::WriteAllText($notesFile, $Notes, (New-Object Text.UTF8Encoding $false))
& $gh release create "v$shown" @visible --repo $repo --title "SimpleTube $shown" --notes-file $notesFile --latest
if ($LASTEXITCODE) { throw 'release of the version failed' }

# the release "updates": created once, then its files are replaced
& $gh release view updates --repo $repo 2>$null | Out-Null
if ($LASTEXITCODE) {
    & $gh release create updates --repo $repo --prerelease --latest=false --title 'Files for automatic updates' --notes 'Used by installed copies of SimpleTube to update themselves. Download the program from the latest release instead.'
    if ($LASTEXITCODE) { throw 'cannot create the release updates' }
}
# new files first (installed copies may be downloading right now), then old versions are removed
& $gh release upload updates @updates --repo $repo --clobber
if ($LASTEXITCODE) { throw 'upload to the release updates failed' }
$names = $updates | ForEach-Object { Split-Path $_ -Leaf }
$old = & $gh release view updates --repo $repo --json assets --jq '.assets[].name'
foreach ($a in $old) { if ($names -notcontains $a) { & $gh release delete-asset updates $a --repo $repo --yes | Out-Null } }
Write-Output "Published v$shown and updated the release 'updates'"
