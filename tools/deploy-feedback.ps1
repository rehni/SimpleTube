<#
  Deploys the Worker that receives reports from the program (feedback\worker.js) to Cloudflare: https://simpletube.rehn.workers.dev/report
  The reports go to the private repository rehni/simpletube-feedback (a file and an issue each).
  Once: npx -y wrangler@4 login  (consent in the browser), and the GitHub token as a secret of the Worker:
        npx -y wrangler@4 secret put GITHUB_TOKEN   (run in feedback\; a fine-grained token for that repository only: Contents and Issues, read and write)
  Exit code = that of wrangler.
#>
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..\feedback')
try { & npx -y wrangler@4 deploy 2>&1 | Out-String | Write-Output; exit $LASTEXITCODE } finally { Pop-Location }
