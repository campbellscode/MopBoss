<#
.SYNOPSIS
  Health and safety check of the hosted development site, run on the server. Read-only.

.DESCRIPTION
  Checks:
    - the access guard in the proxy web.config (IP allowlist, noindex) - fail closed;
    - the API on 127.0.0.1:5100: liveness and readiness (database reachable, exact schema);
    - the website on 127.0.0.1:3100: home page, robots.txt, /quote redirect;
    - no app_offline.htm left behind by an interrupted publish;
    - internal ports not opened in Windows Firewall;
    - with -Public: the public address answers over HTTPS with noindex and hides /health.

  Exit code 0 when everything passes, 1 otherwise.
#>
[CmdletBinding()]
param([switch]$Public, [string]$Root, [ValidateRange(5, 600)][int]$TimeoutSec = 90)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force
$config = Get-MbConfig -Root $Root
$problems = New-Object System.Collections.Generic.List[string]
$proxied = @{ 'X-Forwarded-Proto' = 'https' }   # as the reverse proxy sends it

Write-MbLog "Mop Boss development check (root $($config.Root))."
foreach ($g in (Test-MbAccessGuard $config)) { $problems.Add("Access guard: $g") }
if ($problems.Count -eq 0) { Write-MbLog 'Access guard: tester allowlist and noindex in place.' 'OK' }

foreach ($dir in $config.Paths.Api, $config.Paths.Web) {
    if (Test-Path -LiteralPath (Join-Path $dir 'app_offline.htm')) { $problems.Add("$dir\app_offline.htm is present: the site is offline (publish again, or delete it if no publish is running).") }
}

$api = "http://127.0.0.1:$($config.ApiPort)"
$r = Wait-MbHttp -Url "$api/health/live" -Headers $proxied -TimeoutSec $TimeoutSec
if ($r.Status -ne 200) { $problems.Add("API /health/live answered $($r.Status) $($r.Error).") }
else {
    $r = Invoke-MbHttp -Url "$api/health/ready" -Headers $proxied -TimeoutSec 30
    if ($r.Status -eq 200) { Write-MbLog 'API is up; database reachable with the expected schema.' 'OK' }
    else { $problems.Add("API /health/ready answered $($r.Status): database unreachable or migrations missing.") }
}

$web = "http://127.0.0.1:$($config.WebPort)"
$r = Wait-MbHttp -Url "$web/" -Headers $proxied -TimeoutSec $TimeoutSec
if ($r.Status -ne 200) { $problems.Add("Website / answered $($r.Status) $($r.Error) (see $($config.Root)\logs\web).") }
else {
    Write-MbLog 'Website home page answers.' 'OK'
    $robots = Invoke-MbHttp -Url "$web/robots.txt" -Headers $proxied
    if ($robots.Status -ne 200 -or $robots.Body -notmatch 'Disallow:\s*/\s') { $problems.Add('robots.txt does not disallow everything.') }
    $quote = Invoke-MbHttp -Url "$web/quote" -Headers $proxied
    if ($quote.Status -notin 301, 308) { $problems.Add("/quote answered $($quote.Status) instead of redirecting to /contact.") }
}

if (Get-Command Get-NetFirewallPortFilter -ErrorAction SilentlyContinue) {
    $open = @(Get-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -ErrorAction SilentlyContinue | Where-Object {
        $pf = $_ | Get-NetFirewallPortFilter
        $pf.LocalPort -contains [string]$config.ApiPort -or $pf.LocalPort -contains [string]$config.WebPort
    })
    if ($open.Count -gt 0) { $problems.Add("Windows Firewall allows inbound traffic to an internal port (rule '$($open[0].DisplayName)').") }
    else { Write-MbLog "No inbound firewall rule opens ports $($config.ApiPort) or $($config.WebPort)." 'OK' }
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
