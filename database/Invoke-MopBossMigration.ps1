<#
.SYNOPSIS
  Applies the reviewed database/MopBoss.migrations.idempotent.sql to ONE named Mop Boss
  database, after a server-side preflight, with sqlcmd stopping at the first error.

.DESCRIPTION
  Refuses before connecting unless -Target and -Database agree:
    Development -> MB-Dev
    Production  -> MB-Prod, and only with -ConfirmProduction MB-Prod
    Test        -> MopBossTest_* (disposable databases only)

  Then, before changing anything, it shows what is EXPECTED (target, server, database,
  operation) and what the server ACTUALLY reports for this connection (DB_NAME(), server
  name, login), lists the pending migrations, and stops unless DB_NAME() is exactly the
  expected database. sqlcmd then runs migration-preflight.sql (which checks DB_NAME() again
  and turns on XACT_ABORT) and the migration script on one connection with -b (abort on
  error). Afterwards it lists what was applied and records the outcome in the deployment
  history file, which lives outside the repository and never contains secrets.

  The connection is encrypted (-N). -TrustServerCertificate is refused for Production unless
  SQL Server is on this same machine (localhost, 127.0.0.1, ::1, ".", "(local)", this
  computer's name), where the connection never crosses a network.

  Credentials are never passed on the command line. Use Windows authentication, or set
  SQLCMDUSER and SQLCMDPASSWORD in this shell only (the migration identity, never the
  app's runtime identity).

  These checks prevent mistakes; they do not replace permissions. The MB-Dev migration
  identity must have no rights on MB-Prod, and the reverse.

.EXAMPLE
  ./database/Invoke-MopBossMigration.ps1 -Target Development -Server 'sql.example,1433' -Database MB-Dev -DryRun
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Development', 'Production', 'Test')][string]$Target,
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$Database,
    [string]$ConfirmProduction,
    [switch]$TrustServerCertificate,
    [string]$Sqlcmd = 'sqlcmd',
    # Where the outcome is recorded (outside the repository). Defaults to Documents\MopBoss Deployments.
    [string]$HistoryFile,
    # The commit the migration script came from, when git is not available (for example on the server).
    [string]$Commit,
    # Print the sqlcmd command and stop without connecting.
    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Stop-Migration([string]$Message) {
    Write-Error "$Message Nothing was changed." -ErrorAction Continue
    exit 2
}

function Test-SameMachine([string]$DataSource) {
    $s = $DataSource.Trim()
    if ($s -match '^lpc:') { return $true }
    $s = $s -replace '^(tcp|np|admin):', ''
    if ($s.StartsWith('\\')) { $s = ($s.Substring(2) -split '\\')[0] }
    else { $s = ($s -split ',')[0]; $s = ($s -split '\\')[0] }
    $h = $s.Trim().Trim('[', ']')
    if ($h -in '.', '(local)', '(localdb)', 'localhost' -or $h -ieq $env:COMPUTERNAME) { return $true }
    $ip = $null
    return [System.Net.IPAddress]::TryParse($h, [ref]$ip) -and [System.Net.IPAddress]::IsLoopback($ip)
}

if ($Database -notmatch '^[A-Za-z0-9_-]{1,128}$') { Stop-Migration 'Database name contains unexpected characters.' }

switch ($Target) {
    'Development' {
        if ($Database -cne 'MB-Dev') { Stop-Migration 'Target Development may only migrate MB-Dev.' }
    }
    'Production' {
        if ($Database -cne 'MB-Prod') { Stop-Migration 'Target Production may only migrate MB-Prod.' }
        if ($ConfirmProduction -cne 'MB-Prod') { Stop-Migration 'Migrating MB-Prod requires -ConfirmProduction MB-Prod.' }
        if ($TrustServerCertificate -and -not (Test-SameMachine $Server)) {
            Stop-Migration 'Production must validate the server certificate of a remote SQL Server; remove -TrustServerCertificate.'
        }
    }
    'Test' {
        if (-not $Database.StartsWith('MopBossTest_', [StringComparison]::OrdinalIgnoreCase)) {
            Stop-Migration 'Target Test may only migrate MopBossTest_* databases.'
        }
    }
}

$preflight = Join-Path $PSScriptRoot 'migration-preflight.sql'
$script = Join-Path $PSScriptRoot 'MopBoss.migrations.idempotent.sql'
foreach ($file in $preflight, $script) {
    if (-not (Test-Path -LiteralPath $file)) { Stop-Migration "Missing $file." }
}

$connection = @('-S', $Server, '-d', $Database, '-N', '-l', '30')
if ($TrustServerCertificate) { $connection += '-C' }
$arguments = @(
    '-S', $Server,
    '-d', $Database,
    '-b',          # stop at the first error
    '-I',          # QUOTED_IDENTIFIER ON (sqlcmd defaults to OFF; filtered indexes need it)
    '-N',          # encrypt the connection
    '-l', '30',
    '-v', "ExpectedDatabase=$Database", "MigrationTarget=$Target",
    '-i', "$preflight,$script"
)
if ($TrustServerCertificate) { $arguments += '-C' }

$environment = @{ Development = 'Development'; Production = 'PRODUCTION'; Test = 'Test' }[$Target]
Write-Host ''
Write-Host '==================== Mop Boss database migration ===================='
Write-Host "EXPECTED  Environment : $environment"
Write-Host "          Operation   : Migrate (apply reviewed migrations; never publishes)"
Write-Host "          Server      : $Server"
Write-Host "          Database    : $Database"
Write-Host "Target: $Target  Database: $Database  Server: $Server"
if ($DryRun) {
    Write-Host ("Dry run, not connecting: {0} {1}" -f $Sqlcmd, ($arguments -join ' '))
    exit 0
}

if (-not $Commit) {
    try { $Commit = (& git -C $PSScriptRoot rev-parse --short=12 HEAD 2>$null) } catch { }
    if (-not $Commit) { $Commit = 'unknown' }
}
if (-not $HistoryFile) { $HistoryFile = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'MopBoss Deployments\deployment-history.md' }

function Write-History([string]$Migrations, [string]$Outcome) {
    try {
        $dir = Split-Path -Parent $HistoryFile
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        if (-not (Test-Path -LiteralPath $HistoryFile)) {
            Set-Content -LiteralPath $HistoryFile -Encoding UTF8 -Value @(
                '# Mop Boss deployment history', '',
                'Kept outside the public repository. Never contains secrets.', '',
                '| UTC time | Environment | Operation | Commit | Details | Outcome |',
                '| --- | --- | --- | --- | --- | --- |')
        }
        $row = '| {0} | {1} | Migrate {2} | {3} | {4} | {5} |' -f (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss'), $environment, $Database, $Commit, $Migrations, $Outcome
        Add-Content -LiteralPath $HistoryFile -Encoding UTF8 -Value $row
        Write-Host "Recorded in $HistoryFile"
    } catch { Write-Warning "Could not record the deployment history: $($_.Exception.Message)" }
}

# Any unexpected stop is recorded too (then the script stops with exit 1).
trap { Write-History 'unknown' "FAILED: $($_.Exception.Message -replace '\|', '/')"; break }

function Invoke-Query([string]$Query) {
    $out = & $Sqlcmd @connection -h -1 -W -b -Q "SET NOCOUNT ON; $Query" 2>&1
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd could not run a read-only check (exit $LASTEXITCODE): $($out -join ' ')" }
    return @($out | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
}

try {
    # @(): a single row must stay an array (PowerShell unwraps one-element results to a string).
    $actual = @(Invoke-Query "SELECT DB_NAME() + '|' + CAST(@@SERVERNAME AS nvarchar(128)) + '|' + SUSER_SNAME();")
    if ($actual.Count -ne 1) { throw "expected one row, got $($actual.Count)" }
    $parts = @($actual[0] -split '\|')
    if ($parts.Count -ne 3) { throw "unexpected answer '$($actual[0])'" }
} catch { Write-History 'none' "FAILED: could not connect ($($_.Exception.Message -replace '\|', '/'))"; Stop-Migration "Could not connect to check the database: $($_.Exception.Message)" }
Write-Host "ACTUAL    DB_NAME()   : $($parts[0])"
Write-Host "          Server name : $($parts[1])"
Write-Host "          Login       : $($parts[2])"
if ($parts[0] -cne $Database) {
    Write-History 'none' "REFUSED: connected to '$($parts[0])', expected $Database"
    Stop-Migration "The server reports database '$($parts[0])', not exactly $Database."
}

$historyQuery = "IF OBJECT_ID(N'dbo.__EFMigrationsHistory') IS NOT NULL SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;"
$before = @(Invoke-Query $historyQuery)
$inScript = @([regex]::Matches((Get-Content -LiteralPath $script -Raw), "\[MigrationId\] = N'([^']+)'") | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
$pending = @($inScript | Where-Object { $before -notcontains $_ })
Write-Host "          Applied     : $($before.Count) migration(s)"
Write-Host "          Pending     : $(if ($pending.Count) { $pending -join ', ' } else { 'none' })"
Write-Host '====================================================================='
Write-Host ''

& $Sqlcmd @arguments
$code = $LASTEXITCODE
$after = @()
try { $after = @(Invoke-Query $historyQuery) } catch { }
$applied = @($after | Where-Object { $before -notcontains $_ })
$appliedText = if ($applied.Count) { $applied -join ', ' } else { 'none' }
if ($code -ne 0) {
    Write-History $appliedText "FAILED (sqlcmd exit $code)"
    Write-Error "sqlcmd stopped with exit code $code. Review the output above." -ErrorAction Continue
    exit $code
}
Write-Host "Applied now: $appliedText"
Write-History $appliedText 'Succeeded'
Write-Host "Migration script completed on $Database. Check __EFMigrationsHistory and /health/ready."
