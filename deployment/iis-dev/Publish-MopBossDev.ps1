<#
.SYNOPSIS
  Builds a Mop Boss development deployment bundle: the API and the website from ONE commit.

.DESCRIPTION
  Used by .github/workflows/deploy-dev.yml (on a GitHub-hosted Windows runner) and, for a
  manual bundle, on a developer machine. Produces artifacts\iis-dev\mopboss-dev-<release>.zip:

    manifest.json      commit, branch sequence, mode, workflow run, versions, build id
    checksums.sha256   SHA-256 of every file (checked again on the server before and after unpacking)
    api\               dotnet publish (Release, win-x64, framework-dependent; MopBoss-Dev profile)
    web\               Next.js standalone server: server.js, traced node_modules, .next\static, public

  No secret is read or embedded: the build sees only NEXT_PUBLIC_* values (public by design) and
  the routing mode. Server secrets live on the server (config\api.settings.json, web.runtime.env).

.PARAMETER Commit
  Commit to build (default HEAD). Without -SourceDirectory a temporary detached worktree is
  created at that commit, so uncommitted changes can never end up in a bundle.

.PARAMETER SourceDirectory
  An existing checkout that must be exactly -Commit with no changes (the workflow's checkout).

.PARAMETER SiteUrl
  Public origin baked into the website (contact form and canonical URLs). Change only for the
  isolated test harness.
#>
[CmdletBinding()]
param(
    [string]$Commit = 'HEAD',
    [string]$SourceDirectory,
    [string]$OutputDirectory,
    [ValidateSet('forward', 'rollback')][string]$Mode = 'forward',
    [long]$WorkflowRunId = 0,
    [string]$Repository = 'campbellscode/MopBoss',
    [string]$SourceBranch = 'main',
    [ValidatePattern('^https://[a-z0-9.-]+(:\d+)?$')][string]$SiteUrl = 'https://dev.mopboss513.com'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Build on Windows: the website bundle carries Windows native modules (sharp for image optimisation).' }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repoRoot 'artifacts\iis-dev' }

function Step([string]$m) { Write-Host "== $m" }
function Invoke-Checked([string]$what, [scriptblock]$cmd) {
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)." }
}

$git = if ($SourceDirectory) { $SourceDirectory } else { $repoRoot }
$sha = (& git -C $git rev-parse "$Commit^{commit}").Trim()
if ($sha -notmatch '^[0-9a-f]{40}$') { throw "Not a commit: $Commit" }
$short = $sha.Substring(0, 7)

$worktree = $null
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('mopboss-bundle-' + [guid]::NewGuid().ToString('N'))
try {
    if ($SourceDirectory) {
        $src = (Resolve-Path $SourceDirectory).Path
        $head = (& git -C $src rev-parse HEAD).Trim()
        if ($head -ne $sha) { throw "SourceDirectory is at $head, not $sha." }
        if (& git -C $src status --porcelain --untracked-files=no) { throw 'SourceDirectory has uncommitted changes.' }
    } else {
        $worktree = Join-Path ([System.IO.Path]::GetTempPath()) ('mopboss-src-' + $short + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
        Step "Checking out $sha into a temporary worktree"
        Invoke-Checked 'git worktree add' { & git -C $repoRoot -c core.longpaths=true worktree add --detach $worktree $sha | Out-Null }
        $src = $worktree
    }
    $sequence = [int64](& git -C $src rev-list --count --first-parent $sha)

    # ------------------------------------------------------------ website (Next.js standalone)
    Step 'Website: npm ci'
    $client = Join-Path $src 'mopboss.client'
    Push-Location $client
    try {
        Invoke-Checked 'npm ci' { & npm ci --no-audit --no-fund }
        $buildVars = @{
            NEXT_PUBLIC_DEPLOY_ENV    = 'development'
            NEXT_PUBLIC_QUOTE_MODE    = 'live'
            NEXT_PUBLIC_QUOTE_API_URL = $SiteUrl
            NEXT_PUBLIC_SITE_URL      = $SiteUrl
            NEXT_PUBLIC_CONTENT_AUDIT = '0'
            MOPBOSS_API_ROUTING       = 'reverse-proxy'
            MOPBOSS_NEXT_OUTPUT       = 'standalone'
            NEXT_TELEMETRY_DISABLED   = '1'
            # Never present at build time: runtime-only or secret.
            MOPBOSS_API_PROXY_TARGET  = $null
            MOPBOSS_CONTENT_API       = $null
            MOPBOSS_SITE_SECRET       = $null
            MOPBOSS_CONTENT_SNAPSHOT  = $null
        }
        $saved = @{}
        foreach ($k in $buildVars.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process'); [Environment]::SetEnvironmentVariable($k, $buildVars[$k], 'Process') }
        try {
            Step "Website: next build (development, standalone, $SiteUrl)"
            Invoke-Checked 'next build' { & npx next build }
        } finally { foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') } }
    } finally { Pop-Location }

    $standalone = Join-Path $client '.next\standalone'
    if (-not (Test-Path (Join-Path $standalone 'server.js'))) {
        throw 'No standalone output. This commit predates deployment support (MOPBOSS_NEXT_OUTPUT=standalone).'
    }
    Step 'Website: assembling server, static assets and public files'
    $web = Join-Path $stage 'web'
    New-Item -ItemType Directory -Force -Path $web | Out-Null
    & robocopy $standalone $web /E /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw 'Copying the standalone server failed.' }
    & robocopy (Join-Path $client '.next\static') (Join-Path $web '.next\static') /E /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw 'Copying static assets failed.' }
    $public = Join-Path $client 'public'
    if (Test-Path $public) { & robocopy $public (Join-Path $web 'public') /E /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw 'Copying public files failed.' } }
    # Environment files never ship: runtime settings come from the server.
    Get-ChildItem -LiteralPath $web -Filter '.env*' -File -Force | Remove-Item -Force
    $cache = Join-Path $web '.next\cache'
    if (Test-Path $cache) { Remove-Item -LiteralPath $cache -Recurse -Force }

    $required = @('server.js', 'package.json', '.next\BUILD_ID', '.next\required-server-files.json', '.next\server\app',
                  '.next\static\chunks', 'node_modules\next\package.json', 'node_modules\react\package.json',
                  'node_modules\sharp\package.json', 'node_modules\@img\sharp-win32-x64')
    foreach ($r in $required) { if (-not (Test-Path (Join-Path $web $r))) { throw "Website bundle is missing $r." } }
    $buildId = (Get-Content (Join-Path $web '.next\BUILD_ID') -Raw).Trim()
    $staticCount = @(Get-ChildItem (Join-Path $web '.next\static') -Recurse -File).Count
    $srcStatic = @(Get-ChildItem (Join-Path $client '.next\static') -Recurse -File).Count
    if ($staticCount -ne $srcStatic) { throw "Static assets incomplete ($staticCount of $srcStatic)." }

    # ------------------------------------------------------------ API
    Step 'API: dotnet publish (MopBoss-Dev profile: Release, win-x64, framework-dependent)'
    $api = Join-Path $stage 'api'
    Invoke-Checked 'dotnet publish' {
        & dotnet publish (Join-Path $src 'MopBoss.Server\MopBoss.Server.csproj') -p:PublishProfile=MopBoss-Dev -p:ContinuousIntegrationBuild=true -o $api --nologo -v:minimal
    }
    foreach ($f in 'appsettings.Development.json', 'MopBoss.Server.csproj.user') {
        $p = Join-Path $api $f; if (Test-Path $p) { Remove-Item -LiteralPath $p -Force }
    }
    $forbidden = @(Get-ChildItem -LiteralPath $api -Recurse -File | Where-Object { $_.Name -match '\.(pfx|p12|key)$|^secrets\.json$|^\.env' })
    if ($forbidden.Count -gt 0) { throw "API output contains files that must never ship: $($forbidden[0].Name)." }
    foreach ($r in 'MopBoss.Server.dll', 'MopBoss.Server.exe', 'web.config', 'appsettings.json', 'appsettings.HostedDevelopment.json') {
        if (-not (Test-Path (Join-Path $api $r))) { throw "API output is missing $r." }
    }
    [xml]$wc = Get-Content (Join-Path $api 'web.config') -Raw
    if ($wc.SelectSingleNode('//aspNetCore/environmentVariables')) { throw 'web.config must not carry environment variables (they come from the application pool).' }
    $apiVersion = (Get-Item (Join-Path $api 'MopBoss.Server.dll')).VersionInfo.ProductVersion
    if ($apiVersion -notlike "*$sha*") { throw "API version $apiVersion does not carry commit $sha." }

    # ------------------------------------------------------------ manifest, checksums, zip
    $suffix = if ($WorkflowRunId -gt 0) { "r$WorkflowRunId" } else { 'local-' + (Get-Date -Format 'yyyyMMddHHmmss') }
    $release = "$sequence-$short-$suffix"
    $manifest = [ordered]@{
        schema        = 1
        release       = $release
        commit        = $sha
        sequence      = $sequence
        mode          = $Mode
        repository    = $Repository
        sourceBranch  = $SourceBranch
        workflowRunId = $WorkflowRunId
        builtAt       = (Get-Date).ToUniversalTime().ToString('o')
        builtBy       = $(if ($env:GITHUB_ACTIONS -eq 'true') { 'github-actions' } else { 'local' })
        siteUrl       = $SiteUrl
        api           = [ordered]@{ version = $apiVersion }
        web           = [ordered]@{ buildId = $buildId; node = (& node --version).Trim(); next = (Get-Content (Join-Path $web 'node_modules\next\package.json') -Raw | ConvertFrom-Json).version }
    }
    ($manifest | ConvertTo-Json -Depth 4) | Set-Content -LiteralPath (Join-Path $stage 'manifest.json') -Encoding UTF8

    Step 'Checksums'
    $base = $stage.TrimEnd('\') + '\'
    $lines = Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.FullName.Substring($base.Length).Replace('\', '/')
    }
    [System.IO.File]::WriteAllLines((Join-Path $stage 'checksums.sha256'), [string[]]$lines)

    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    $zip = Join-Path (Resolve-Path $OutputDirectory).Path "mopboss-dev-$release.zip"
    if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$zip.sha256" -Value "$hash  $(Split-Path $zip -Leaf)" -Encoding ASCII

    Write-Host ''
    Write-Host "Bundle:   $zip"
    Write-Host "SHA-256:  $hash"
    Write-Host "Release:  $release  (commit $sha, sequence $sequence, $Mode)"
    Write-Host "API:      $apiVersion"
    Write-Host "Website:  build $buildId, $staticCount static files, $($lines.Count) files in all"
    if ($env:GITHUB_OUTPUT) {
        Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "bundle=$zip", "bundle_name=$(Split-Path $zip -Leaf)", "sha256=$hash", "release=$release", "sequence=$sequence" -Encoding UTF8
    }
} finally {
    if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
    if ($worktree) {
        & git -C $repoRoot -c core.longpaths=true worktree remove --force $worktree 2>$null
        if (Test-Path $worktree) { Remove-Item -LiteralPath $worktree -Recurse -Force -ErrorAction SilentlyContinue }
        & git -C $repoRoot worktree prune
    }
}
