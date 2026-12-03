<#
.SYNOPSIS
  Explicit, authorised rollback to a release that is still on the server.

.DESCRIPTION
  Run by an administrator on the server. Lists the releases kept in C:\MopBoss-Dev\releases, or
  puts one of them live again (by default the release that was live before the current one).

  A restore is the only way, besides a deploy-dev.yml run with mode "rollback", to go back to an
  older commit: normal deployments refuse downgrades. The release's files are checked against
  their checksums, the database schema must match that release exactly (migrations are never
  reversed; if MB-Dev has a newer migration, an older build is refused), traffic is switched,
  and health is checked. The reason is recorded in state\history.jsonl.

.EXAMPLE
  .\Restore-MopBossDev.ps1 -List
.EXAMPLE
  .\Restore-MopBossDev.ps1 -Reason "Contact form broken in 91-abc1234"
.EXAMPLE
  .\Restore-MopBossDev.ps1 -Release 88-1a2b3c4-r123456 -Reason "Back to last week's build"
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High', DefaultParameterSetName = 'Restore')]
param(
    [Parameter(ParameterSetName = 'List', Mandatory)][switch]$List,
    [Parameter(ParameterSetName = 'Restore')][string]$Release,
    [Parameter(ParameterSetName = 'Restore', Mandatory)][ValidateLength(5, 200)][string]$Reason,
    [string]$Root
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force
$config = Get-MbConfig -Root $Root
$state = Get-MbState $config

if ($List) {
    $rows = foreach ($d in Get-ChildItem -LiteralPath $config.Paths.Releases -Directory | Sort-Object LastWriteTime -Descending) {
        try { $m = Read-MbManifest $d.FullName } catch { continue }
        [pscustomobject]@{
            Live     = $(if ($state -and $state.release -eq $m.release) { '*' } else { '' })
            Release  = $m.release
            Commit   = $m.commit.Substring(0, 12)
            Sequence = $m.sequence
            Mode     = $m.mode
            Built    = $m.builtAt
        }
    }
    $rows | Format-Table -AutoSize
    if ($state) { "Live: $($state.release) ($($state.outcome) $($state.at)); previous: $($state.previous)" }
    return
}

if (-not $Release) {
    if (-not $state -or -not $state.previous) { throw 'No previous release is recorded; name one with -Release (see -List).' }
    $Release = $state.previous
}
if ($Release -notmatch '^[A-Za-z0-9._-]{1,80}$') { throw 'Not a release id.' }
$dir = Join-Path $config.Paths.Releases $Release
if (-not (Test-Path -LiteralPath $dir)) { throw "Release $Release is not on this server (see -List)." }

$target = "release $Release"
if ($state) { $target += " (live now: $($state.release))" }
if (-not $PSCmdlet.ShouldProcess($target, 'Restore')) { return }

try { $lock = Enter-MbLock $config } catch { Write-MbLog $_.Exception.Message 'FAIL'; exit 1 }
try {
    Start-MbLog $config "restore-$Release"
    Write-MbLog "Authorised rollback by $([Environment]::UserName): $Reason"
    $ok = Invoke-MbDeployment $config $dir -Source "restore: $Reason" -Restore
    if ($ok) { exit 0 } else { exit 1 }
} catch {
    Write-MbLog $_.Exception.Message 'FAIL'
    exit 1
} finally { Exit-MbLock $lock }
