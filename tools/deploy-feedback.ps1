<#
  Deploys the Worker that receives reports from the program (feedback\worker.js) to Cloudflare: https://simpletube.rehn.workers.dev/report
  The reports go to the private repository rehni/simpletube-feedback (a file and an issue each).
  Once (in a window without CLOUDFLARE_API_TOKEN, see below): npx -y wrangler@4 login  (consent in the browser), and the GitHub token as a secret of the Worker:
        npx -y wrangler@4 secret put GITHUB_TOKEN   (run in feedback\; a fine-grained token for that repository only: Contents and Issues, read and write)
  Exit code = that of wrangler.
#>
$ErrorActionPreference = 'Stop'
# CLOUDFLARE_API_TOKEN and CLOUDFLARE_ACCOUNT_ID of this computer belong to another Cloudflare account (AI pictures), wrangler would use them
Remove-Item Env:CLOUDFLARE_API_TOKEN, Env:CLOUDFLARE_ACCOUNT_ID -ErrorAction SilentlyContinue
Push-Location (Join-Path $PSScriptRoot '..\feedback')
# wrangler writes notes to stderr, which would stop Windows PowerShell
$ErrorActionPreference = 'Continue'; $env:WRANGLER_HIDE_BANNER = 'true'
try { & cmd /c "npx -y wrangler@4 deploy 2>&1"; exit $LASTEXITCODE } finally { Pop-Location }
