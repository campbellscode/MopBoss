<#
.SYNOPSIS
  Builds the Mop Boss website (Next.js standalone) for dev.mopboss513.com as a ready-to-deploy
  IIS site folder. Run automatically by the MopBoss-Dev publish profile; can be run on its own.

.DESCRIPTION
  1. Copies mopboss.client into artifacts\iis-dev\web-src (no node_modules, .next, test output,
     .env* or *.user files), so a running `next dev` and local .env files are never involved.
  2. npm ci there when package-lock.json changed since the last build.
  3. next build with the development deployment's public settings (NEXT_PUBLIC_* values are
     public by design). Runtime-only and secret variables are cleared for the build.
  4. Lays out -OutputDirectory: server.js, traced node_modules, .next\static, public, plus the
     IIS files web.config (ASP.NET Core Module, out-of-process node) and mopboss-start.js.

  No secret is read or written. The server's secrets stay in C:\MopBoss-Dev\config\web.runtime.env,
  which mopboss-start.js reads on the server when IIS starts the site.

.EXAMPLE
  .\Build-MopBossDevWeb.ps1 -OutputDirectory ..\..\artifacts\iis-dev\web
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidatePattern('^https://[a-z0-9.-]+(:\d+)?$')][string]$SiteUrl = 'https://dev.mopboss513.com',
    # Paths on the SERVER, written into web.config.
    [string]$ServerRoot = 'C:\MopBoss-Dev',
    [string]$ServerNode = 'C:\Program Files\nodejs\node.exe'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$client = Join-Path $repoRoot 'mopboss.client'
$work = Join-Path $repoRoot 'artifacts\iis-dev\web-src'
$out = [System.IO.Path]::GetFullPath($OutputDirectory)
if (-not $out.StartsWith((Join-Path $repoRoot 'artifacts\'), [StringComparison]::OrdinalIgnoreCase)) {
    throw "OutputDirectory must be under $repoRoot\artifacts (it is emptied first)."
}

function Step([string]$m) { Write-Host "MopBoss-Dev website: $m" }
function Invoke-Cmd([string]$what, [string]$command) {
    # Through cmd with stderr merged, so tool warnings on stderr never abort Windows PowerShell.
    & cmd.exe /d /c "$command 2>&1"
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)." }
}
function Copy-Tree([string]$from, [string]$to, [string[]]$extra = @()) {
    & robocopy $from $to /E /NFL /NDL /NJH /NJS /NP @extra | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying $from failed (robocopy $LASTEXITCODE)." }
}

# ------------------------------------------------------------ source copy
Step "copying sources to $work"
New-Item -ItemType Directory -Force -Path $work | Out-Null
& robocopy $client $work /MIR /NFL /NDL /NJH /NJS /NP `
    /XD node_modules .next obj playwright-report test-results `
    /XF '.env*' '*.user' 'tsconfig.tsbuildinfo' | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying the website sources failed (robocopy $LASTEXITCODE)." }
$envFiles = @(Get-ChildItem -LiteralPath $work -Filter '.env*' -File -Force)
if ($envFiles.Count -gt 0) { throw "Refusing to build with $($envFiles[0].Name) in the build folder." }

# ------------------------------------------------------------ dependencies
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $lockHash = [BitConverter]::ToString($sha.ComputeHash([System.IO.File]::ReadAllBytes((Join-Path $work 'package-lock.json')))).Replace('-', '') }
finally { $sha.Dispose() }
$stamp = Join-Path $work 'node_modules\.mopboss-lock.sha256'
$installed = if (Test-Path -LiteralPath $stamp) { (Get-Content -LiteralPath $stamp -Raw).Trim() } else { '' }
Push-Location $work
try {
    if ($installed -ne $lockHash) {
        Step 'npm ci'
        Invoke-Cmd 'npm ci' 'npm ci --no-audit --no-fund'
        Set-Content -LiteralPath $stamp -Value $lockHash -Encoding ASCII
    } else { Step 'dependencies unchanged (package-lock.json); npm ci skipped' }

    # ------------------------------------------------------------ next build
    $buildVars = [ordered]@{
        NEXT_PUBLIC_DEPLOY_ENV    = 'development'
        NEXT_PUBLIC_QUOTE_MODE    = 'live'
        NEXT_PUBLIC_QUOTE_API_URL = $SiteUrl
        NEXT_PUBLIC_SITE_URL      = $SiteUrl
        NEXT_PUBLIC_CONTENT_AUDIT = '0'
        MOPBOSS_API_ROUTING       = 'reverse-proxy'
        MOPBOSS_NEXT_OUTPUT       = 'standalone'
        NEXT_TELEMETRY_DISABLED   = '1'
        NODE_ENV                  = $null
        # Never present at build time: runtime-only or secret.
        MOPBOSS_API_PROXY_TARGET  = $null
        MOPBOSS_CONTENT_API       = $null
        MOPBOSS_SITE_SECRET       = $null
        MOPBOSS_CONTENT_SNAPSHOT  = $null
    }
    $saved = @{}
    foreach ($k in $buildVars.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process'); [Environment]::SetEnvironmentVariable($k, $buildVars[$k], 'Process') }
    try {
        Step "next build (development, standalone, $SiteUrl)"
        Invoke-Cmd 'next build' 'npx --no-install next build'
    } finally { foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') } }
} finally { Pop-Location }

# ------------------------------------------------------------ site folder
$standalone = Join-Path $work '.next\standalone'
if (-not (Test-Path (Join-Path $standalone 'server.js'))) { throw 'next build produced no standalone server (.next\standalone\server.js).' }
Step "assembling $out"
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Tree $standalone $out
Copy-Tree (Join-Path $work '.next\static') (Join-Path $out '.next\static')
if (Test-Path (Join-Path $work 'public')) { Copy-Tree (Join-Path $work 'public') (Join-Path $out 'public') }
# Environment files never ship: runtime settings come from the server.
Get-ChildItem -LiteralPath $out -Filter '.env*' -File -Force | Remove-Item -Force
$cache = Join-Path $out '.next\cache'
if (Test-Path $cache) { Remove-Item -LiteralPath $cache -Recurse -Force }

# IIS: web.config (paths on the server) and the start script.
$templates = Join-Path $PSScriptRoot 'templates'
$wc = (Get-Content -LiteralPath (Join-Path $templates 'web.site.config') -Raw).Replace('{{ROOT}}', $ServerRoot).Replace('{{NODE}}', $ServerNode)
if ($wc -match '\{\{[A-Z_]+\}\}') { throw "web.site.config still has a placeholder: $($Matches[0])." }
[System.IO.File]::WriteAllText((Join-Path $out 'web.config'), $wc, (New-Object System.Text.UTF8Encoding($false)))
Copy-Item -LiteralPath (Join-Path $templates 'mopboss-start.js') -Destination (Join-Path $out 'mopboss-start.js')

$required = @('web.config', 'mopboss-start.js', 'server.js', 'package.json', '.next\BUILD_ID', '.next\required-server-files.json',
              '.next\server\app', '.next\static\chunks', 'node_modules\next\package.json', 'node_modules\react\package.json',
              'node_modules\sharp\package.json', 'node_modules\@img\sharp-win32-x64')
foreach ($r in $required) { if (-not (Test-Path (Join-Path $out $r))) { throw "Website output is missing $r." } }
$staticCount = @(Get-ChildItem (Join-Path $out '.next\static') -Recurse -File).Count
$srcStatic = @(Get-ChildItem (Join-Path $work '.next\static') -Recurse -File).Count
if ($staticCount -ne $srcStatic) { throw "Static assets incomplete ($staticCount of $srcStatic)." }
$buildId = (Get-Content (Join-Path $out '.next\BUILD_ID') -Raw).Trim()
$files = @(Get-ChildItem -LiteralPath $out -Recurse -File -Force).Count
Step "ready: build $buildId, $staticCount static files, $files files"
