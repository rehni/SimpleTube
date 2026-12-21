<#
  Builds the application with the compiler that is part of Windows (.NET Framework 4.8); nothing is downloaded.
    build.ps1 -Package <folder>       portable folder: SimpleTube.exe + app\<version>\  (data\ is never touched)
    build.ps1 -Release <folder>       files for a GitHub release: app-<version>.zip and update.json,
                                      with -Tools also SimpleTube-<version>-setup.exe and SimpleTube-<version>-portable.zip
    -Tools <folder>                   folder with mpv\, yt-dlp\ and deno\; adds them to the package and to the release
    -Version 1.2.3                    version other than in files\component.json
    -Test                             test build (see src\app\Test.cs)
#>
param([string]$Package, [string]$Release, [string]$Tools, [string]$Version, [switch]$Test)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src'; $files = Join-Path $PSScriptRoot 'files'
$about = [IO.File]::ReadAllText((Join-Path $files 'component.json')) | ConvertFrom-Json
if (-not $Version) { $Version = $about.version }
$about.version = $Version
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, it is '$Version'" }
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('simpletube-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $tmp $Version
$shown = $Version -replace '\.0$', ''      # users see two numbers (0.13), the third is only for the updater and stays 0
New-Item -ItemType Directory -Path $app | Out-Null
$utf8 = New-Object Text.UTF8Encoding $false

function Get-ToolVersion($name) {
    $exe = Join-Path $Tools "$name\$name.exe"
    $t = if ($name -eq 'mpv') { (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion } else { (& $exe --version | Select-Object -First 1) }
    $m = [regex]::Match($t, '\d+\.\d+\.\d+')
    if (-not $m.Success) { throw "Cannot read the version of $name from '$t'" }
    $m.Value
}
function Copy-Tool($name, $target) {
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $Tools $name) -File | Where-Object { $_.Name -eq "$name.exe" -or $_.Name -like 'LICENSE*' } | Copy-Item -Destination $target
    # "test" = arguments of a trial run after download
    [IO.File]::WriteAllText("$target\component.json", ([ordered]@{ name = $name; version = (Get-ToolVersion $name); run = "$name.exe"; test = '--version' } | ConvertTo-Json), $utf8)
}
function New-Component($name, $v, $folder) {
    $zip = Join-Path $Release "$name-$v.zip"
    [IO.File]::Delete($zip)
    [IO.Compression.ZipFile]::CreateFromDirectory($folder, $zip)
    [ordered]@{ name = $name; version = $v; url = "$name-$v.zip"; sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLower() }
}

try {
    [IO.File]::WriteAllText("$tmp\Version.cs", "[assembly: System.Reflection.AssemblyVersion(`"$Version`")]", $utf8)
    $common = '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/utf8output', '/warnaserror+', "/win32icon:$src\app.ico"
    if ($Test) { $common += '/define:TEST' }
    & "$fw\csc.exe" $common "/out:$app\launcher.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "$src\launcher\Launcher.cs" "$src\launcher\Updates.cs"
    if ($LASTEXITCODE) { throw 'The launcher did not compile' }
    $ref = "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", 'System.Xaml.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll' | ForEach-Object { "/r:$_" }
    # the sign-in window (SignIn.cs): Microsoft Edge WebView2 from NuGet, kept in lib\webview2
    $webview = Join-Path $PSScriptRoot 'lib\webview2'
    $ref += "/r:$webview\Microsoft.Web.WebView2.Core.dll", "/r:$webview\Microsoft.Web.WebView2.Wpf.dll"
    $cs = Get-ChildItem -LiteralPath "$src\app" -Filter *.cs | ForEach-Object FullName
    & "$fw\csc.exe" $common $ref "/out:$app\PlayerApp.exe" "/resource:$src\app\MainWindow.xaml,MainWindow.xaml" "/resource:$src\app.ico,app.ico" $cs "$tmp\Version.cs"
    if ($LASTEXITCODE) { throw 'The application did not compile' }
    Get-ChildItem -LiteralPath $files -File | Copy-Item -Destination $app
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination $app      # GPL-3.0 of the project
    Get-ChildItem -LiteralPath $webview -Filter *.dll | Copy-Item -Destination $app
    Copy-Item -LiteralPath "$webview\LICENSE" -Destination "$app\LICENSE-WebView2"
    [IO.File]::WriteAllText("$app\component.json", ($about | ConvertTo-Json), $utf8)
    [IO.File]::WriteAllText("$app\PlayerApp.exe.config", '<?xml version="1.0"?><configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup></configuration>', $utf8)
    function New-Package($Package) {
        New-Item -ItemType Directory -Force -Path (Join-Path $Package 'app') | Out-Null
        Copy-Item -LiteralPath "$app\launcher.exe" -Destination (Join-Path $Package 'SimpleTube.exe') -Force
        $target = Join-Path $Package "app\$Version"
        if (Test-Path -LiteralPath $target) { [IO.Directory]::Delete($target, $true) }
        Copy-Item -LiteralPath $app -Destination $target -Recurse
        if ($Tools) {
            foreach ($n in $about.tools) { Copy-Tool $n (Join-Path $Package "tools\$n\$(Get-ToolVersion $n)") }
        }
    }
    if ($Package) { New-Package $Package }
    if ($Release) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        New-Item -ItemType Directory -Force -Path $Release | Out-Null
        $components = @(New-Component 'app' $Version $app)
        if ($Tools) { foreach ($n in $about.tools) { Copy-Tool $n "$tmp\$n"; $components += New-Component $n (Get-ToolVersion $n) "$tmp\$n" } }
        [IO.File]::WriteAllText((Join-Path $Release 'update.json'), (ConvertTo-Json @{ components = $components } -Depth 4), $utf8)
        if ($Tools) {
            $optimal = [IO.Compression.CompressionLevel]::Optimal
            New-Package "$tmp\SimpleTube"
            $zip = Join-Path $Release "SimpleTube-$shown-portable.zip"; [IO.File]::Delete($zip)
            [IO.Compression.ZipFile]::CreateFromDirectory("$tmp\SimpleTube", $zip, $optimal, $true)
            # the uninstaller is the installer without the package
            $setup = $common + $ref + "/resource:$files\languages.txt,languages.txt"
            & "$fw\csc.exe" $setup "/out:$tmp\SimpleTube\uninstall.exe" "$src\setup\Setup.cs"
            if ($LASTEXITCODE) { throw 'The uninstaller did not compile' }
            [IO.Compression.ZipFile]::CreateFromDirectory("$tmp\SimpleTube", "$tmp\package.zip", $optimal, $false)
            # the installer knows its version and where newer ones are (it tells about a newer release before installing)
            [IO.File]::WriteAllText("$tmp\about.txt", "$Version`n$($about.repository)`n", $utf8)
            & "$fw\csc.exe" $setup "/resource:$tmp\package.zip,package.zip" "/resource:$tmp\about.txt,about.txt" "/out:$(Join-Path $Release "SimpleTube-$shown-setup.exe")" "$src\setup\Setup.cs"
            if ($LASTEXITCODE) { throw 'The installer did not compile' }
        }
    }
    "Built version $Version"
} finally { if ([IO.Directory]::Exists($tmp)) { [IO.Directory]::Delete($tmp, $true) } }
