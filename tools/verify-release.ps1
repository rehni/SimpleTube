<#
  Checks a published release on GitHub: it is the latest one, it has only the installer (SimpleTube-setup.exe, the same for many versions) and the portable zip,
  and update.json of the release 'updates' names this version of the application with the right sha256 of its zip.
    tools\verify-release.ps1 [-Version 0.9.0]      (default: the version in files\component.json)
  Prints OK or ERROR lines; the exit code is the number of errors.
#>
param([string]$Version, [string]$Repo = 'rehni/SimpleTube')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Version) { $Version = (Get-Content (Join-Path $root 'files\component.json') -Raw | ConvertFrom-Json).version }
$gh = Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages\GitHub.cli_Microsoft.Winget.Source_8wekyb3d8bbwe\bin\gh.exe'
if (-not (Test-Path $gh)) { $gh = 'gh' }
$shown = $Version -replace '\.0$', ''      # tag and file names have two numbers (0.13), update.json three (0.13.0)
$errors = 0
function Check($name, $ok, $detail) {
    if ($ok) { Write-Output "OK     $name  $detail" } else { Write-Output "ERROR  $name  $detail"; $script:errors++ }
}

$latest = & $gh release view -R $Repo --json tagName --jq .tagName
Check 'latest release' ($latest -eq "v$shown") $latest
$assets = @(& $gh release view "v$shown" -R $Repo --json assets --jq '.assets[].name' | Sort-Object)
$expected = @("SimpleTube-$shown-portable.zip", 'SimpleTube-setup.exe')
Check 'files of the release' ((Compare-Object $assets $expected) -eq $null) ($assets -join ', ')

$work = Join-Path ([IO.Path]::GetTempPath()) ('simpletube-verify-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    $base = "https://github.com/$Repo/releases/download/updates"
    Invoke-WebRequest "$base/update.json" -OutFile "$work\update.json" -UseBasicParsing
    $update = Get-Content "$work\update.json" -Raw | ConvertFrom-Json
    $app = $update.components | Where-Object { $_.name -eq 'app' }
    Check 'update.json names the version' ($app.version -eq $Version) $app.version
    Invoke-WebRequest "$base/$($app.url)" -OutFile "$work\app.zip" -UseBasicParsing
    $sha = (Get-FileHash "$work\app.zip" -Algorithm SHA256).Hash.ToLower()
    Check 'sha256 of the application' ($sha -eq $app.sha256) $app.url
    $updateAssets = @(& $gh release view updates -R $Repo --json assets --jq '.assets[].name')
    foreach ($c in $update.components) { Check "update file $($c.name)" ($updateAssets -contains $c.url) $c.url }
    # what the installer window offers (src\setup\choices.json with texts)
    $choices = try { Invoke-WebRequest "$base/setup-choices.json" -OutFile "$work\setup-choices.json" -UseBasicParsing; Get-Content "$work\setup-choices.json" -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $null }
    Check 'setup-choices.json of the installer' ($choices -and @($choices.choices | Where-Object { $_ }).Count -gt 1) "$(@($choices.choices).Count) choices"
} finally { Remove-Item $work -Recurse -Force }
exit $errors
