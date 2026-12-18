<#
  Quick check of files\languages.txt without starting the program (the look test checks it too, but takes minutes):
  every key of [en] exists in all languages (title-pattern is optional), nothing unknown is added, {0} is kept where English has it,
  no line is doubled, the file has no BOM and LF line endings.
    tools\check-languages.ps1
  Prints one line per language; the exit code is the number of problems.
#>
$ErrorActionPreference = 'Stop'
$path = Join-Path (Split-Path $PSScriptRoot -Parent) 'files\languages.txt'
$bytes = [IO.File]::ReadAllBytes($path)
$problems = 0
if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { Write-Output 'ERROR  the file starts with a BOM'; $problems++ }
$text = [Text.Encoding]::UTF8.GetString($bytes)
if ($text.Contains("`r")) { Write-Output 'ERROR  CR in line endings, LF only'; $problems++ }

$langs = [ordered]@{}; $current = $null
foreach ($line in $text -split "`n") {
    if ($line -match '^\[(\w+)\]') { $current = $Matches[1]; $langs[$current] = [ordered]@{}; continue }
    if (-not $current -or $line -match '^\s*(#|$)') { continue }
    if ($line -match '^([a-z0-9-]+) = (.*)$') {
        if ($langs[$current].Contains($Matches[1])) { Write-Output "ERROR  [$current] $($Matches[1]) twice"; $problems++ }
        $langs[$current][$Matches[1]] = $Matches[2]
    } else { Write-Output "ERROR  [$current] not a 'key = text' line: $line"; $problems++ }
}
$en = $langs['en']
foreach ($l in $langs.Keys) {
    $t = $langs[$l]
    $missing = @($en.Keys | Where-Object { $_ -ne 'title-pattern' -and -not $t.Contains($_) })      # title-pattern only where Latin letters are not enough
    $extra = @($t.Keys | Where-Object { -not $en.Contains($_) })
    $format = @($en.Keys | Where-Object { $t.Contains($_) -and $en[$_].Contains('{0}') -and (($t[$_] -split ' \|\| ') | Where-Object { -not $_.Contains('{0}') }) })
    $n = $missing.Count + $extra.Count + $format.Count; $problems += $n
    $detail = @()
    if ($missing) { $detail += 'missing: ' + ($missing -join ' ') }
    if ($extra) { $detail += 'unknown: ' + ($extra -join ' ') }
    if ($format) { $detail += 'without {0}: ' + ($format -join ' ') }
    Write-Output ('{0}  {1}  {2} keys  {3}' -f $(if ($n) { 'ERROR' } else { 'OK   ' }), $l, $t.Count, ($detail -join '; '))
}
Write-Output "$($langs.Count) languages"
exit $problems
