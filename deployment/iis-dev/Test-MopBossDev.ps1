<#
.SYNOPSIS
  Health and safety check of the hosted development site, run on the server.

.DESCRIPTION
  Read-only. Checks:
    - the access guard in the proxy web.config (IP allowlist, noindex) - fail closed;
    - the live release: API liveness and readiness (database + exact schema), API build =
      recorded commit, website build id, pages, static assets, image optimisation, /quote
      redirect, robots.txt, unsigned refresh hook refused;
    - no interrupted deployment;
    - internal ports not opened in Windows Firewall;
    - with -Public: the public address answers over HTTPS with noindex and hides /health.

  Exit code 0 when everything passes, 1 otherwise.
#>
[CmdletBinding()]
param([switch]$Public, [string]$Root, [ValidateRange(5, 600)][int]$TimeoutSec = 30)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force
$config = Get-MbConfig -Root $Root
$problems = New-Object System.Collections.Generic.List[string]

Write-MbLog "Mop Boss development check ($($config.HostMode) host, root $($config.Root))."
foreach ($g in (Test-MbAccessGuard $config)) { $problems.Add("Access guard: $g") }
if ($problems.Count -eq 0) { Write-MbLog 'Access guard: tester allowlist and noindex in place.' 'OK' }

$state = Get-MbState $config
$manifest = $null
if (-not $state) { $problems.Add('No release has been deployed yet.') }
else {
    Write-MbLog "Live release $($state.release), commit $($state.commit), $($state.outcome) $($state.at) by $($state.by)."
    $dir = Join-Path $config.Paths.Releases $state.release
    if (Test-Path -LiteralPath $dir) { $manifest = Read-MbManifest $dir } else { $problems.Add("Live release folder $dir is missing (rollback to it is impossible).") }
}
$interrupted = Get-MbInterruptedSwitch $config
if ($interrupted) { $problems.Add("A switch to $($interrupted.release) started $($interrupted.startedAt) never finished; redeploy or run Restore-MopBossDev.ps1.") }

foreach ($f in (Test-MbDeployment $config $manifest -Deadline (Get-Date).AddSeconds($TimeoutSec))) { $problems.Add($f) }

if ($config.HostMode -eq 'IIS') {
    $svc = Get-Service -Name $config.WebService -ErrorAction SilentlyContinue
    if (-not $svc) { $problems.Add("Service $($config.WebService) is not installed.") }
    elseif ($svc.Status -ne 'Running') { $problems.Add("Service $($config.WebService) is $($svc.Status).") }
    if (Get-Command Get-NetFirewallPortFilter -ErrorAction SilentlyContinue) {
        $open = @(Get-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -ErrorAction SilentlyContinue | Where-Object {
            $pf = $_ | Get-NetFirewallPortFilter
            $pf.LocalPort -contains [string]$config.ApiPort -or $pf.LocalPort -contains [string]$config.WebPort
        })
        if ($open.Count -gt 0) { $problems.Add("Windows Firewall allows inbound traffic to an internal port (rule '$($open[0].DisplayName)').") }
        else { Write-MbLog "No inbound firewall rule opens ports $($config.ApiPort) or $($config.WebPort)." 'OK' }
    }
}

if ($Public) {
    $site = $config.PublicUrl
    $r = Invoke-MbHttp -Url "$site/"
    if ($r.Status -eq 0) { $problems.Add("Public address unreachable from this server: $($r.Error)") }
    elseif ($r.Status -eq 404) { Write-MbLog 'Public address answers 404 to this server: its own address is not on the tester list (expected unless added).' 'WARN' }
    elseif ($r.Status -ne 200) { $problems.Add("Public / answered $($r.Status).") }
    if ($r.Status -ne 0 -and $r.Headers['X-Robots-Tag'] -notmatch 'noindex') { $problems.Add('Public responses lack X-Robots-Tag: noindex.') }
    if ($r.Status -eq 200) {
        if ((Invoke-MbHttp -Url "$site/health/ready").Status -ne 404) { $problems.Add('/health/ready is reachable publicly.') }
        $plain = Invoke-MbHttp -Url ($site -replace '^https:', 'http:')
        if ($plain.Status -notin 301, 308) { $problems.Add("Plain HTTP answered $($plain.Status) instead of redirecting to HTTPS.") }
    }
}

if ($problems.Count -eq 0) { Write-MbLog 'All checks passed.' 'OK'; exit 0 }
foreach ($p in $problems) { Write-MbLog $p 'FAIL' }
exit 1
