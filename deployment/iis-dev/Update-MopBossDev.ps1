<#
.SYNOPSIS
  Deploys a Mop Boss development release on the server (pull model).

.DESCRIPTION
  -Watch   Run by the scheduled task as the restricted deploy account. Asks GitHub (outbound
           HTTPS only) for the newest approved deployment of the "development" environment
           created by deploy-dev.yml, verifies it, downloads its bundle, verifies the bundle's
           SHA-256 and GitHub build provenance, then deploys it. Results are reported back as
           GitHub deployment statuses. Older waiting deployments are marked superseded.

  -BundlePath  Manual deployment of a bundle file by an administrator. Provenance is verified
           unless -AllowUnattested is given (a bundle built locally with Publish-MopBossDev.ps1).

  Every deployment: one at a time (lock), access guard present (fail closed), no downgrade or
  replay unless the release is an explicit rollback, database schema must match exactly (no
  migration is ever applied), health checked after the switch, previous release restored
  automatically if the new one is unhealthy.
#>
[CmdletBinding(DefaultParameterSetName = 'Watch')]
param(
    [Parameter(ParameterSetName = 'Watch')][switch]$Watch,
    [Parameter(ParameterSetName = 'Bundle', Mandatory)][string]$BundlePath,
    [Parameter(ParameterSetName = 'Bundle')][switch]$AllowUnattested,
    [Parameter(ParameterSetName = 'Bundle')][switch]$Rollback,
    [string]$Root
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force

$config = Get-MbConfig -Root $Root

if ($PSCmdlet.ParameterSetName -eq 'Bundle') {
    try { $lock = Enter-MbLock $config } catch { Write-MbLog $_.Exception.Message 'FAIL'; exit 1 }
    try {
        Start-MbLog $config 'manual'
        $bundle = (Resolve-Path -LiteralPath $BundlePath).Path
        Write-MbLog "Bundle $bundle, SHA-256 $(Get-MbSha256 $bundle)."
        if ($AllowUnattested) { Write-MbLog 'Provenance NOT verified (-AllowUnattested): only for bundles you built yourself.' 'WARN' }
        else {
            $token = $null
            if (Test-Path -LiteralPath $config.Paths.Token) { $token = Get-MbGitHubToken $config }
            Test-MbAttestation $config $token $bundle
        }
        $dir = Expand-MbBundle $config $bundle
        $ok = Invoke-MbDeployment $config $dir -Source 'manual-bundle' -Rollback:$Rollback
        if ($ok) { exit 0 } else { exit 1 }
    } catch {
        Write-MbLog $_.Exception.Message 'FAIL'
        exit 1
    } finally { Exit-MbLock $lock }
}

# ------------------------------------------------------------------ -Watch (scheduled task)

try { $lock = Enter-MbLock $config } catch { Write-Host $_.Exception.Message; exit 0 }   # another run is busy
$deploymentId = $null
$token = $null
try {
    $token = Get-MbGitHubToken $config
    $deployments = @(Invoke-MbGitHub $config $token "deployments?environment=$($config.Environment)&task=$([uri]::EscapeDataString($config.DeploymentTask))&per_page=10")
    $processed = @()
    if (Test-Path -LiteralPath $config.Paths.Processed) { $processed = @(Get-Content -LiteralPath $config.Paths.Processed) }

    $waiting = @()
    foreach ($d in $deployments) {
        if ($processed -contains [string]$d.id) { continue }
        $latest = @(Invoke-MbGitHub $config $token "deployments/$($d.id)/statuses?per_page=1")
        if ($latest.Count -gt 0 -and $latest[0].state -eq 'queued') { $waiting += $d }
    }
    if ($waiting.Count -eq 0) { exit 0 }   # nothing to do; no log noise every two minutes

    $candidate = $waiting | Sort-Object { [datetime]$_.created_at } -Descending | Select-Object -First 1
    Start-MbLog $config "github-$($candidate.id)"
    foreach ($old in $waiting | Where-Object { $_.id -ne $candidate.id }) {
        Write-MbLog "Deployment $($old.id) is superseded by $($candidate.id)."
        Invoke-MbGitHub $config $token "deployments/$($old.id)/statuses" -Method POST -Body @{ state = 'error'; description = "Superseded by deployment $($candidate.id)." } | Out-Null
        Add-Content -LiteralPath $config.Paths.Processed -Value $old.id
    }

    $deploymentId = $candidate.id
    Add-Content -LiteralPath $config.Paths.Processed -Value $deploymentId   # never processed twice, whatever happens next
    $status = { param($state, $text) Invoke-MbGitHub $config $token "deployments/$deploymentId/statuses" -Method POST -Body @{
            state = $state; description = $text.Substring(0, [Math]::Min(140, $text.Length)); environment_url = $config.PublicUrl; auto_inactive = $true } | Out-Null }
    & $status 'in_progress' 'Server agent: verifying the approved build.'

    $run = $null; $artifact = $null
    try { $run = Invoke-MbGitHub $config $token "actions/runs/$([int64]$candidate.payload.run_id)" } catch { }
    try { $artifact = Invoke-MbGitHub $config $token "actions/artifacts/$([int64]$candidate.payload.artifact_id)" } catch { }
    $reason = Test-MbGitHubDeployment $config $candidate $run $artifact -Processed $processed
    if ($reason) { throw "Refused: $reason." }
    Write-MbLog "Deployment $deploymentId approved in run $($run.id) for commit $($candidate.sha) ($($candidate.payload.mode))."

    New-Item -ItemType Directory -Force -Path $config.Paths.Incoming | Out-Null
    $download = Join-Path $config.Paths.Incoming "artifact-$($artifact.id).zip"
    $unpack = Join-Path $config.Paths.Incoming "artifact-$($artifact.id)"
    if (Test-Path -LiteralPath $unpack) { Remove-Item -LiteralPath $unpack -Recurse -Force }
    Save-MbGitHubArtifact $config $token $artifact.id $download
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($download, $unpack)
    $inner = @(Get-ChildItem -LiteralPath $unpack -Filter 'mopboss-dev-*.zip' -File)
    if ($inner.Count -ne 1) { throw 'The artifact must contain exactly one bundle.' }
    $bundle = $inner[0].FullName
    $hash = Get-MbSha256 $bundle
    if ($hash -ne $candidate.payload.sha256) { throw "Bundle SHA-256 $hash is not the approved $($candidate.payload.sha256)." }
    Write-MbLog "Bundle SHA-256 matches the approved build." 'OK'
    Test-MbAttestation $config $token $bundle

    $dir = Expand-MbBundle $config $bundle
    $mismatch = Test-MbManifestMatch $config (Read-MbManifest $dir) $candidate
    if ($mismatch) { throw "Refused: $mismatch." }

    & $status 'in_progress' 'Server agent: checking the database and switching traffic.'
    $ok = Invoke-MbDeployment $config $dir -Source "github-deployment-$deploymentId"
    $state = Get-MbState $config
    if ($ok) { & $status 'success' "Live: $($state.release) (commit $($candidate.sha.Substring(0, 7)))." }
    else {
        $text = 'Not deployed or rolled back; see the server log.'
        $last = Get-Content -LiteralPath $config.Paths.History -Tail 2 | ForEach-Object { $_ | ConvertFrom-Json }
        if ($last) { $text = "Outcome: $(($last | ForEach-Object { $_.outcome }) -join ', '). Live: $(if ($state) { $state.release } else { 'none' })." }
        & $status 'failure' $text
    }
    Remove-Item -LiteralPath $download, $unpack -Recurse -Force -ErrorAction SilentlyContinue
    if ($ok) { exit 0 } else { exit 1 }
} catch {
    $message = $_.Exception.Message -replace '(?i)(bearer\s+)\S+', '$1[redacted]' -replace '(gh[pousr]_|github_pat_)[A-Za-z0-9_]+', '[redacted]'
    Write-MbLog $message 'FAIL'
    if (-not $deploymentId) {
        # Before a deployment is picked (token, network, GitHub): keep one running error log, not a file per run.
        try {
            New-Item -ItemType Directory -Force -Path $config.Paths.DeployLogs | Out-Null
            Add-Content -LiteralPath (Join-Path $config.Paths.DeployLogs 'agent-errors.log') -Encoding UTF8 -Value ('{0} FAIL {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $message)
        } catch { }
    }
    if ($deploymentId -and $token) {
        try {
            Invoke-MbGitHub $config $token "deployments/$deploymentId/statuses" -Method POST -Body @{
                state = 'error'; description = $message.Substring(0, [Math]::Min(140, $message.Length)) } | Out-Null
        } catch { Write-MbLog 'Could not report the error to GitHub.' 'WARN' }
    }
    exit 1
} finally { Exit-MbLock $lock }
