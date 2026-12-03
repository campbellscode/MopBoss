<#
.SYNOPSIS
  "Migrate" / "Migrate prod": applies the reviewed migrations to ONE environment's database on this
  server, as that environment's own migration login. Run on the VPS as administrator. Never publishes.

.DESCRIPTION
  For -Environment Dev (MB-Dev, mbdev_migrator) or Prod (MB-Prod, mbprod_migrator, and only with
  -ConfirmProduction MB-Prod):
    1. Refuses if the migration login can open the other environment's database.
    2. Backs up the database (COPY_ONLY, CHECKSUM) and verifies the backup.
    3. Gives the migration login a one-time random password and enables it (never displayed).
    4. Runs database\Invoke-MopBossMigration.ps1, which shows EXPECTED and ACTUAL (DB_NAME(), server,
       login), lists pending migrations, refuses unless DB_NAME() is exactly the database, runs the
       DB_NAME() preflight and the idempotent script, and records the outcome in <root>\logs\deployment-history.md.
    5. Always disables the migration login again and scrambles its password.
    6. Re-applies the runtime login's permissions from database\least-privilege.sql (GRANT is idempotent).

.EXAMPLE
  .\Invoke-MopBossServerMigration.ps1 -Environment Dev
  .\Invoke-MopBossServerMigration.ps1 -Environment Prod -ConfirmProduction MB-Prod
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Dev', 'Prod')][string]$Environment,
    [string]$ConfirmProduction,
    [string]$Commit = 'unknown'
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MopBoss.Environments.ps1')
$cfg = Get-MopBossEnvironment $Environment
$other = Get-MopBossEnvironment $cfg.Other
$databaseFolder = (Resolve-Path (Join-Path $PSScriptRoot '..\..\database')).Path

if ($cfg.Name -eq 'Prod' -and $ConfirmProduction -cne $cfg.Database) { throw "Migrating $($cfg.Database) requires -ConfirmProduction $($cfg.Database). Nothing was changed." }
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this as administrator.' }

function New-Secret([int]$Bytes) {
    $b = New-Object byte[] $Bytes
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    return ([Convert]::ToBase64String($b)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + 'Aa1-'
}
function Open-Sql([string]$Database) {
    Add-Type -AssemblyName System.Data
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $cfg.SqlServer; $b['Initial Catalog'] = $Database; $b['Integrated Security'] = $true
    $b['Encrypt'] = $true; $b['TrustServerCertificate'] = $true; $b['Connect Timeout'] = 15; $b['Application Name'] = 'MopBoss-Migrate'
    $c = New-Object System.Data.SqlClient.SqlConnection($b.ConnectionString); $c.Open(); return $c
}
function Invoke-Sql($Connection, [string]$Sql, [int]$Timeout = 60) {
    $q = $Connection.CreateCommand(); $q.CommandText = $Sql; $q.CommandTimeout = $Timeout
    return $q.ExecuteScalar()
}
function Test-UserIn([string]$Database, [string]$Login) {
    $c = Open-Sql 'master'
    try { return [int](Invoke-Sql $c "SELECT COUNT(*) FROM [$Database].sys.database_principals dp JOIN sys.server_principals sp ON sp.sid = dp.sid WHERE sp.name = N'$Login'") -gt 0 }
    finally { $c.Close() }
}

Write-Host "==================== $($cfg.Label) migration (server) ===================="
Write-Host "EXPECTED  Environment : $($cfg.Label)"
Write-Host "          Operation   : Migrate $($cfg.Database) (no publishing)"
Write-Host "          SQL Server  : $($cfg.SqlServer)"
Write-Host "          Database    : $($cfg.Database), as $($cfg.MigrationLogin)"

# 1. Separation: neither of this environment's logins may open the other database.
foreach ($login in $cfg.MigrationLogin, $cfg.RuntimeLogin) {
    if (Test-UserIn $other.Database $login) { throw "$login has a user in $($other.Database); refusing to migrate. Nothing was changed." }
}

# 2. Backup.
$c = Open-Sql 'master'
try {
    if ([string](Invoke-Sql $c "SELECT name FROM sys.databases WHERE name = N'$($cfg.Database)'") -cne $cfg.Database) { throw "$($cfg.Database) not found." }
    $dir = [string](Invoke-Sql $c "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000))")
    $file = Join-Path $dir ("{0}-premigration-{1}.bak" -f $cfg.Database, (Get-Date -Format 'yyyyMMdd-HHmmss'))
    [void](Invoke-Sql $c "BACKUP DATABASE [$($cfg.Database)] TO DISK = N'$file' WITH COPY_ONLY, CHECKSUM, INIT" 1800)
    [void](Invoke-Sql $c "RESTORE VERIFYONLY FROM DISK = N'$file' WITH CHECKSUM" 1800)
    Write-Host "Backup    : $file (verified)"
} finally { $c.Close() }

# 3-5. One-time migration password; always disabled again.
$c = Open-Sql 'master'
try {
    $exists = [int](Invoke-Sql $c "SELECT COUNT(*) FROM sys.server_principals WHERE name = N'$($cfg.MigrationLogin)'")
    $once = New-Secret 36
    if ($exists -eq 0) { [void](Invoke-Sql $c "CREATE LOGIN [$($cfg.MigrationLogin)] WITH PASSWORD = N'$once', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$($cfg.Database)]") }
    else { [void](Invoke-Sql $c "ALTER LOGIN [$($cfg.MigrationLogin)] WITH PASSWORD = N'$once'") }
    $d = Open-Sql $cfg.Database
    try {
        if ([string](Invoke-Sql $d 'SELECT DB_NAME()') -cne $cfg.Database) { throw 'Connected to the wrong database.' }
        [void](Invoke-Sql $d @"
IF DATABASE_PRINCIPAL_ID(N'$($cfg.MigrationLogin)') IS NULL CREATE USER [$($cfg.MigrationLogin)] FOR LOGIN [$($cfg.MigrationLogin)];
ALTER ROLE db_ddladmin ADD MEMBER [$($cfg.MigrationLogin)];
ALTER ROLE db_datareader ADD MEMBER [$($cfg.MigrationLogin)];
ALTER ROLE db_datawriter ADD MEMBER [$($cfg.MigrationLogin)];
"@)
    } finally { $d.Close() }
    [void](Invoke-Sql $c "ALTER LOGIN [$($cfg.MigrationLogin)] ENABLE")
} finally { $c.Close() }

$code = 1
try {
    $env:SQLCMDUSER = $cfg.MigrationLogin; $env:SQLCMDPASSWORD = $once
    $args2 = @{
        Target = $cfg.MigrationTarget; Server = $cfg.SqlServer; Database = $cfg.Database
        TrustServerCertificate = $true; HistoryFile = $cfg.History; Commit = $Commit
    }
    if ($cfg.Name -eq 'Prod') { $args2.ConfirmProduction = $ConfirmProduction }
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $databaseFolder 'Invoke-MopBossMigration.ps1') `
        -Target $args2.Target -Server $args2.Server -Database $args2.Database -TrustServerCertificate `
        -HistoryFile $args2.HistoryFile -Commit $args2.Commit $(if ($args2.ContainsKey('ConfirmProduction')) { '-ConfirmProduction'; $args2.ConfirmProduction })
    $code = $LASTEXITCODE
} finally {
    Remove-Item Env:\SQLCMDUSER, Env:\SQLCMDPASSWORD -ErrorAction SilentlyContinue
    $once = $null
    $c = Open-Sql 'master'
    try { [void](Invoke-Sql $c "ALTER LOGIN [$($cfg.MigrationLogin)] WITH PASSWORD = N'$(New-Secret 36)'; ALTER LOGIN [$($cfg.MigrationLogin)] DISABLE") }
    finally { $c.Close() }
    Write-Host "$($cfg.MigrationLogin) disabled again."
}
if ($code -ne 0) { throw "The migration stopped (exit $code). See the output above; the backup is $file." }

# 6. Runtime permissions (least-privilege.sql, section 1), if the runtime user exists in this database.
$grants = @(Get-Content -LiteralPath (Join-Path $databaseFolder 'least-privilege.sql') | Where-Object { $_ -match '^\s*GRANT\s' } |
    ForEach-Object { ($_ -replace '--.*$', '').Trim().Replace('<RUNTIME_USER>', $cfg.RuntimeLogin) })
$d = Open-Sql $cfg.Database
try {
    if ([int](Invoke-Sql $d "SELECT COUNT(*) FROM sys.database_principals WHERE name = N'$($cfg.RuntimeLogin)'") -gt 0) {
        foreach ($g in $grants) { [void](Invoke-Sql $d $g) }
        Write-Host "Runtime permissions applied for $($cfg.RuntimeLogin) ($($grants.Count) GRANT statements from least-privilege.sql)."
    } else { Write-Host "$($cfg.RuntimeLogin) has no user in $($cfg.Database) yet; permissions will be applied by Repair-MopBoss.ps1 -ProvisionDatabase and the next migration." }
} finally { $d.Close() }
Write-Host "Done: $($cfg.Database) migrated. History: $($cfg.History)"
