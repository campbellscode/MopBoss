<#
.SYNOPSIS
  Prepares ONE Mop Boss IIS site (Dev or Prod) so its publish profile can deploy the whole application
  into it. Run on the VPS as administrator; safe to run again. Also: -Describe (what the server
  actually has, compared with what is expected) and -Verify (after publishing).

.DESCRIPTION
  Every name, folder, port, database and login comes from MopBoss.Environments.ps1:

    Dev   site dev.mopboss513  https://dev.mopboss513.com  C:\MopBoss-Dev   MB-Dev   HostedDevelopment  ports 5100/3100
    Prod  site mopboss513      https://mopboss513.com      C:\MopBoss-Prod  MB-Prod  Production         ports 5200/3200

  Layout after this script and the first publish:
    Site (C:\inetpub\sites\<site>)
      /       website: Next.js run by node through the ASP.NET Core Module (the site's own pool)
      /api    API: ASP.NET Core child application in its own pool (MopBoss-Dev-API / MopBoss-Prod-API)
    <root>\config   secrets and settings (never published): api.settings.json, web.runtime.env, dataprotection.pfx
    <root>\data     uploaded photos (media) and the website's content snapshot (web)
    <root>\logs     website output, repair logs, deployment history

  It refuses to act on the other environment's site, folders or database. What it does, only to
  that environment's objects (other sites are never touched):
    1. Checks IIS modules, Node.js, Web Deploy and the site (Prod: renames the old "Mop Boss 513"
       site definition to mopboss513 once; same site ID, bindings and certificate).
    2. Backs up applicationHost.config, administration.config and the site's web.config.
    3. Keeps existing settings; creates only what is missing. Dev asks for the SQL server and the
       mbdev_runtime password. Prod (-ProvisionDatabase) creates the mbprod_runtime login with a
       random password that is written straight into api.settings.json and never shown.
       Each environment gets its own Site secret and its own Data Protection certificate.
    4. Dev only: removes the separate MopBoss-Dev-API / MopBoss-Dev-Web site definitions of an
       earlier setup (no folder or file is deleted).
    5. Pools (Prod: ApplicationPoolIdentity), the /api application, and loopback-only bindings
       for the server's own calls.
    6. Access rules in IIS's own configuration for the site: HTTPS only, its host names only
       (Prod: www redirects to https://mopboss513.com), noindex on Dev only, hidden internal endpoints, /media.
    7. Replaces an old site web.config with a placeholder (backed up).
    8. File permissions for the two pools, and Web Deploy access for the publishing account.
    9. Restarts the site's pools and starts the site.

.EXAMPLE
  .\Repair-MopBoss.ps1 -Environment Dev
  .\Repair-MopBoss.ps1 -Environment Prod -ProvisionDatabase
  .\Repair-MopBoss.ps1 -Environment Prod -Describe
  .\Repair-MopBoss.ps1 -Environment Prod -Verify
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Dev', 'Prod')][string]$Environment,
    [string]$PublishUser,
    [switch]$Verify,
    # Read-only: print EXPECTED and ACTUAL configuration; exit 1 if they differ.
    [switch]$Describe,
    # With -Describe: also write the report to this file (the publish profile reads it).
    [string]$StateFile,
    # Prod, first run only: create the runtime SQL login and write the settings file without prompts.
    [switch]$ProvisionDatabase
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'  # no progress records on stderr when run remotely (Web Deploy runCommand)
. (Join-Path $PSScriptRoot 'MopBoss.Environments.ps1')
$cfg = Get-MopBossEnvironment $Environment

$OldSites   = @('MopBoss-Dev-API', 'MopBoss-Dev-Web')   # an earlier Dev design only
$OldWebPool = 'MopBoss-Dev-Web'
$MsDeploy   = Join-Path $env:ProgramFiles 'IIS\Microsoft Web Deploy V3\msdeploy.exe'
$Admins     = '*S-1-5-32-544'
$System     = '*S-1-5-18'
$SiteName   = $cfg.SiteName
$SitePath   = $cfg.SitePath
$Root       = $cfg.Root
$Config     = $cfg.Config
$Settings   = $cfg.Settings
$Runtime    = $cfg.Runtime
$Pfx        = $cfg.Pfx
$ApiPath    = $cfg.ApiPath
$ApiPool    = $cfg.ApiPool
$ApiPort    = $cfg.ApiPort
$WebPort    = $cfg.WebPort

function Say([string]$m, [string]$level = 'INFO') {
    $color = @{ INFO = 'Gray'; OK = 'Green'; WARN = 'Yellow'; FAIL = 'Red' }[$level]
    Write-Host ('{0} {1,-4} {2}' -f (Get-Date -Format 'HH:mm:ss'), $level, $m) -ForegroundColor $color
}
function Grant([string]$Path, [string]$Ace) {
    & icacls $Path /grant $Ace | Out-Null
    if ($LASTEXITCODE) { throw "icacls /grant $Ace failed on $Path" }
}
function Restrict([string]$Path) {
    # Administrators and SYSTEM only (plus explicit grants added later); no inherited access.
    & icacls $Path /inheritance:r /grant:r "${Admins}:F" "${System}:F" | Out-Null
    if ($LASTEXITCODE) { throw "icacls failed on $Path" }
}
function New-Secret([int]$Bytes) {
    $b = New-Object byte[] $Bytes
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    return ([Convert]::ToBase64String($b)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}
function Read-EnvFile([string]$Path) {
    $vars = [ordered]@{}
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        $t = $line.Trim().TrimStart([char]0xFEFF)
        if (-not $t -or $t.StartsWith('#')) { continue }
        $i = $t.IndexOf('=')
        if ($i -gt 0) { $vars[$t.Substring(0, $i).Trim()] = $t.Substring($i + 1).Trim() }
    }
    return $vars
}
function Get-PoolPrincipal([string]$Pool) {
    $pm = Get-ItemProperty "IIS:\AppPools\$Pool" -Name processModel
    switch ([string]$pm.identityType) {
        'ApplicationPoolIdentity' { return "IIS AppPool\$Pool" }
        'SpecificUser' { return [string]$pm.userName }
        'NetworkService' { return '*S-1-5-20' }
        'LocalService' { return '*S-1-5-19' }
        'LocalSystem' { return '*S-1-5-18' }
    }
    throw "Pool $Pool has an unexpected identity type $($pm.identityType)."
}
function Set-PoolForCore([string]$Pool, [switch]$X64) {
    $pp = "IIS:\AppPools\$Pool"
    Set-ItemProperty $pp -Name managedRuntimeVersion -Value ''
    Set-ItemProperty $pp -Name startMode -Value 'AlwaysRunning'
    Set-ItemProperty $pp -Name autoStart -Value $true   # start again after an IIS restart or a reboot
    Set-ItemProperty $pp -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty $pp -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
    Set-ItemProperty $pp -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)
    if ($X64) { Set-ItemProperty $pp -Name enable32BitAppOnWin64 -Value $false }
    if ($cfg.PoolIdentity) { Set-ItemProperty $pp -Name processModel.identityType -Value $cfg.PoolIdentity }
}
function Invoke-Local([string]$Url) {
    $req = [Net.HttpWebRequest]::Create($Url)
    $req.AllowAutoRedirect = $false; $req.Timeout = 60000
    try { $res = $req.GetResponse() } catch [Net.WebException] { if ($_.Exception.Response) { $res = $_.Exception.Response } else { return 0 } }
    try { return [int]$res.StatusCode } finally { $res.Dispose() }
}
function Open-Sql([string]$Database) {
    Add-Type -AssemblyName System.Data
    $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $b['Data Source'] = $cfg.SqlServer; $b['Initial Catalog'] = $Database; $b['Integrated Security'] = $true
    $b['Encrypt'] = $true; $b['TrustServerCertificate'] = $true; $b['Connect Timeout'] = 15; $b['Application Name'] = 'Repair-MopBoss'
    $c = New-Object System.Data.SqlClient.SqlConnection($b.ConnectionString); $c.Open(); return $c
}
function Invoke-Sql($Connection, [string]$Sql) {
    $q = $Connection.CreateCommand(); $q.CommandText = $Sql; $q.CommandTimeout = 60
    return $q.ExecuteScalar()
}

# ------------------------------------------------------------------ preconditions
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this in an elevated (Run as administrator) Windows PowerShell.' }
Import-Module WebAdministration
Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')

# ------------------------------------------------------------------ -Describe: expected vs actual (read-only)
if ($Describe) {
    $lines = New-Object System.Collections.Generic.List[string]
    $problems = New-Object System.Collections.Generic.List[string]
    $override = if ($cfg.RequireTestInbox) { 'set (test inbox)' } else { 'none' }
    $lines.Add("EXPECTED  Environment  : $($cfg.Label)")
    $lines.Add("          IIS site     : $SiteName -> $SitePath (website), $SiteName/api -> $ApiPath (pool $ApiPool)")
    $lines.Add("          ASP.NET env  : $($cfg.AspNetEnvironment)")
    $lines.Add("          Settings     : $Settings")
    $lines.Add("          Database     : $($cfg.Database) as $($cfg.RuntimeLogin)")
    $lines.Add("          Test inbox   : $override")
    $site = Get-Website -Name $SiteName -ErrorAction SilentlyContinue
    if (-not $site) { $problems.Add("IIS site $SiteName not found") ; $lines.Add("ACTUAL    IIS site     : (not found)") }
    else {
        $physical = [Environment]::ExpandEnvironmentVariables($site.physicalPath).TrimEnd('\')
        $app = Get-WebApplication -Site $SiteName -Name 'api'
        $appPath = if ($app) { [Environment]::ExpandEnvironmentVariables($app.PhysicalPath).TrimEnd('\') } else { '(none)' }
        $appPool = if ($app) { $app.applicationPool } else { '(none)' }
        $lines.Add("ACTUAL    IIS site     : $SiteName (id $($site.id), $($site.State)) -> $physical, /api -> $appPath (pool $appPool)")
        if ($physical -ne $SitePath) { $problems.Add("site folder is $physical") }
        if ($appPath -ne $ApiPath) { $problems.Add("/api folder is $appPath") }
        if ($appPool -ne $ApiPool) { $problems.Add("/api pool is $appPool") }
    }
    $vars = @{}
    if (Test-Path "IIS:\AppPools\$ApiPool") {
        (Get-Item "IIS:\AppPools\$ApiPool").environmentVariables.Collection | ForEach-Object { $vars[$_.name] = $_.value }
    }
    $aspnet = if ($vars.ContainsKey('ASPNETCORE_ENVIRONMENT')) { $vars['ASPNETCORE_ENVIRONMENT'] } else { '(not set)' }
    $settingsVar = if ($vars.ContainsKey('MOPBOSS_SETTINGS_FILE')) { $vars['MOPBOSS_SETTINGS_FILE'] } else { '(not set)' }
    $lines.Add("          ASP.NET env  : $aspnet (pool $ApiPool), settings file $settingsVar")
    if ($aspnet -cne $cfg.AspNetEnvironment) { $problems.Add("ASPNETCORE_ENVIRONMENT is $aspnet") }
    if ($settingsVar -ne $Settings) { $problems.Add("MOPBOSS_SETTINGS_FILE is $settingsVar") }
    if (-not (Test-Path -LiteralPath $Settings)) { $problems.Add("$Settings missing"); $lines.Add("          Database     : (no settings file)") }
    else {
        $s = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
        Add-Type -AssemblyName System.Data
        $b = New-Object System.Data.SqlClient.SqlConnectionStringBuilder([string]$s.ConnectionStrings.MopBoss)
        $db = [string]$b['Initial Catalog']; $login = [string]$b['User ID']
        $actualDb = '(not checked)'
        try {
            $b['Connect Timeout'] = 15
            $c = New-Object System.Data.SqlClient.SqlConnection($b.ConnectionString); $c.Open()
            try { $actualDb = [string](Invoke-Sql $c 'SELECT DB_NAME()') } finally { $c.Close() }
        } catch { $actualDb = "(could not connect: $($_.Exception.Message -replace '\s+', ' '))" }
        $smtpOverride = if ($s.PSObject.Properties['Smtp'] -and $s.Smtp.DevelopmentRecipientOverride) { 'set (test inbox)' } else { 'none' }
        $smtpHost = if ($s.PSObject.Properties['Smtp'] -and $s.Smtp.Host) { 'configured' } else { 'not configured' }
        $lines.Add("          Database     : settings name $db as $login; server reports DB_NAME() = $actualDb")
        $lines.Add("          Email        : SMTP $smtpHost; test inbox $smtpOverride")
        if ($db -cne $cfg.Database) { $problems.Add("settings database is $db") }
        if ($actualDb -cne $cfg.Database) { $problems.Add("DB_NAME() is $actualDb") }
        if ($login -ne $cfg.RuntimeLogin) { $problems.Add("runtime login is $login") }
        if ($smtpOverride -ne $override) { $problems.Add("test inbox is $smtpOverride") }
        if ($cfg.Name -eq 'Prod' -and $smtpHost -ne 'configured') { $problems.Add('SMTP is not configured') }
    }
    if ($problems.Count -eq 0) { $lines.Add("RESULT    MATCH: the server is configured as $($cfg.Label).") }
    else { $lines.Add("RESULT    MISMATCH: $($problems -join '; '). Nothing should be deployed or migrated.") }
    $lines | ForEach-Object { Write-Host $_ }
    if ($StateFile) {
        $dir = Split-Path -Parent $StateFile
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        [IO.File]::WriteAllLines($StateFile, [string[]]$lines, (New-Object Text.UTF8Encoding($false)))
    }
    if ($problems.Count -gt 0) { exit 1 } else { exit 0 }
}

if ($Verify) {
    $fail = 0
    foreach ($check in @(
            @("http://127.0.0.1:$ApiPort/api/health/live", 'API is running'),
            @("http://127.0.0.1:$ApiPort/api/health/ready", "API reaches $($cfg.Database) with the expected schema"),
            @("http://127.0.0.1:$WebPort/", 'website home page'),
            @("http://127.0.0.1:$WebPort/robots.txt", 'website robots.txt'))) {
        $code = Invoke-Local $check[0]
        if ($code -eq 200) { Say "$($check[1]): OK" 'OK' } else { Say "$($check[1]): HTTP $code ($($check[0]))" 'FAIL'; $fail++ }
    }
    foreach ($f in (Join-Path $SitePath 'app_offline.htm'), (Join-Path $ApiPath 'app_offline.htm')) {
        if (Test-Path $f) { Say "$f is present: the application is offline (publish again)." 'FAIL'; $fail++ }
    }
    if ($fail) { Say "See $Root\logs\web (website) and Event Viewer > Application (API)." 'WARN'; exit 1 }
    Say 'All checks passed.' 'OK'; exit 0
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
New-Item -ItemType Directory -Force -Path (Join-Path $Root 'logs') | Out-Null
$transcript = Join-Path $Root "logs\repair-$stamp.log"
Start-Transcript -Path $transcript | Out-Null
try {
    Say "Environment: $($cfg.Label) (site $SiteName, $($cfg.SiteUrl), $($cfg.Database), $Root)"
    Say '1. Checking prerequisites'
    $site = Get-Website -Name $SiteName -ErrorAction SilentlyContinue
    if (-not $site -and $cfg.LegacySiteName) {
        $legacy = Get-Website -Name $cfg.LegacySiteName -ErrorAction SilentlyContinue
        if ($legacy -and [Environment]::ExpandEnvironmentVariables($legacy.physicalPath).TrimEnd('\') -eq $SitePath) {
            $sm0 = New-Object Microsoft.Web.Administration.ServerManager
            $sm0.Sites[$cfg.LegacySiteName].Name = $SiteName
            $sm0.CommitChanges()
            Say "Renamed IIS site '$($cfg.LegacySiteName)' to $SiteName (same ID $($legacy.id), bindings and certificate)." 'OK'
            $site = Get-Website -Name $SiteName
        }
    }
    if (-not $site) { throw "IIS site $SiteName not found." }
    Assert-MopBossNotOther $cfg $site.name 'Site'
    $physical = [Environment]::ExpandEnvironmentVariables($site.physicalPath).TrimEnd('\')
    if ($physical -ne $SitePath) { throw "Site $SiteName points to $physical, expected $SitePath." }
    $modules = @(Get-WebGlobalModule | ForEach-Object Name)
    foreach ($m in 'AspNetCoreModuleV2', 'RewriteModule', 'ApplicationRequestRouting', 'IpRestrictionModule') {
        if ($modules -notcontains $m) { throw "IIS module $m is missing (.NET 10 Hosting Bundle, URL Rewrite, ARR, IP and Domain Restrictions)." }
    }
    if (-not (Test-Path $cfg.Node)) { throw "Node.js not found at $($cfg.Node)." }
    if (-not (Test-Path $MsDeploy)) { throw "Web Deploy not found ($MsDeploy)." }
    $https = @(Get-WebBinding -Name $SiteName -Protocol https)
    if ($https.Count -eq 0) { Say "$SiteName has no HTTPS binding; add your certificate binding for $($cfg.HostName)." 'WARN' }
    Say "Site $SiteName (ID $($site.id)) at $SitePath, pool $($site.applicationPool)." 'OK'

    Say '2. Backing up IIS configuration and the site web.config'
    $backup = Join-Path $Root "backups\repair-$stamp"
    New-Item -ItemType Directory -Force -Path $backup | Out-Null
    $inetcfg = Join-Path $env:windir 'System32\inetsrv\config'
    Copy-Item (Join-Path $inetcfg 'applicationHost.config') $backup
    if (Test-Path (Join-Path $inetcfg 'administration.config')) { Copy-Item (Join-Path $inetcfg 'administration.config') $backup }
    $siteConfig = Join-Path $SitePath 'web.config'
    if (Test-Path $siteConfig) { Copy-Item $siteConfig (Join-Path $backup "$SiteName.web.config") }
    Say "Backups in $backup." 'OK'

    Say "3. Settings and secrets ($Config)"
    foreach ($sub in 'config', 'data\media', 'data\web', 'logs\web', 'backups') { New-Item -ItemType Directory -Force -Path (Join-Path $Root $sub) | Out-Null }
    New-Item -ItemType Directory -Force -Path $ApiPath | Out-Null
    Restrict $Config; & icacls $Config /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" | Out-Null
    if (-not (Test-Path $Settings)) {
        if (Test-Path $Pfx) { throw "$Pfx exists without api.settings.json; restore api.settings.json from your backup first." }
        Say 'api.settings.json does not exist yet: creating it.' 'WARN'
        Add-Type -AssemblyName System.Data
        $csb = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        if ($cfg.Name -eq 'Prod') {
            if (-not $ProvisionDatabase) { throw 'Prod has no api.settings.json yet: run again with -ProvisionDatabase (creates the mbprod_runtime login).' }
            # The runtime login: a random password, set on the SQL login and written straight into the
            # settings file. It is never displayed. Only a user in MB-Prod; nothing in any other database.
            $plainSql = (New-Secret 36) + 'Aa1-'   # always meets the SQL password policy (upper, lower, digit, symbol)
            $c = Open-Sql 'master'
            try {
                $exists = Invoke-Sql $c "SELECT COUNT(*) FROM sys.server_principals WHERE name = N'$($cfg.RuntimeLogin)'"
                if ($exists -eq 0) { [void](Invoke-Sql $c "CREATE LOGIN [$($cfg.RuntimeLogin)] WITH PASSWORD = N'$plainSql', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$($cfg.Database)]") }
                else { [void](Invoke-Sql $c "ALTER LOGIN [$($cfg.RuntimeLogin)] WITH PASSWORD = N'$plainSql'; ALTER LOGIN [$($cfg.RuntimeLogin)] ENABLE") }
            } finally { $c.Close() }
            $c = Open-Sql $cfg.Database
            try {
                if ((Invoke-Sql $c 'SELECT DB_NAME()') -cne $cfg.Database) { throw "Connected to the wrong database; expected $($cfg.Database)." }
                [void](Invoke-Sql $c "IF DATABASE_PRINCIPAL_ID(N'$($cfg.RuntimeLogin)') IS NULL CREATE USER [$($cfg.RuntimeLogin)] FOR LOGIN [$($cfg.RuntimeLogin)]")
            } finally { $c.Close() }
            $csb['Data Source'] = $cfg.SqlServer
            Say "SQL login $($cfg.RuntimeLogin) ready (user in $($cfg.Database) only; permissions are granted after migrating)." 'OK'
        } else {
            $sql = Read-Host 'SQL Server that hosts MB-Dev (as in your connection strings, e.g. localhost or localhost,1433)'
            $sqlPw = Read-Host -AsSecureString 'Password of the SQL login mbdev_runtime'
            $plainSql = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sqlPw))
            # [string]: Read-Host output is PSObject-wrapped, which the builder's indexer rejects.
            $csb['Data Source'] = [string]$sql
        }
        $csb['Initial Catalog'] = $cfg.Database; $csb['User ID'] = $cfg.RuntimeLogin; $csb['Password'] = [string]$plainSql
        # Encrypted. The certificate check is skipped only because SQL Server is on this same machine.
        $csb['Encrypt'] = $true; $csb['TrustServerCertificate'] = $true; $csb['Application Name'] = $ApiPool
        $pfxPassword = New-Secret 32
        # -Provider: with -KeySpec and no provider, Windows may pick the smart card provider and ask for a card.
        $cert = New-SelfSignedCertificate -Subject "CN=$($cfg.PublishProfile) Data Protection" -KeyAlgorithm RSA -KeyLength 3072 -KeySpec KeyExchange `
            -Provider 'Microsoft Enhanced RSA and AES Cryptographic Provider' `
            -KeyExportPolicy Exportable -KeyUsage KeyEncipherment, DataEncipherment -CertStoreLocation 'Cert:\LocalMachine\My' -NotAfter (Get-Date).AddYears(10)
        try { Export-PfxCertificate -Cert $cert -FilePath $Pfx -Password (ConvertTo-SecureString $pfxPassword -AsPlainText -Force) | Out-Null }
        finally { Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($cert.Thumbprint)" -DeleteKey }   # the temporary copy made just now; the PFX keeps it
        $json = [ordered]@{
            ConnectionStrings = [ordered]@{ MopBoss = $csb.ConnectionString }
            Site              = [ordered]@{ SharedSecret = (New-Secret 48) }
            DataProtection    = [ordered]@{ CertificatePath = $Pfx; CertificatePassword = $pfxPassword }
            Media             = [ordered]@{ Root = (Join-Path $Root 'data\media') }
            Smtp              = [ordered]@{ Host = ''; Port = 587; Security = 'StartTls'; Username = ''; Password = ''; From = ''; To = ''; DevelopmentRecipientOverride = '' }
        } | ConvertTo-Json -Depth 4
        [IO.File]::WriteAllText($Settings, $json, (New-Object Text.UTF8Encoding($false)))
        Restrict $Settings
        $plainSql = $null; $csb = $null; $json = $null
        Say "Created $Settings and $Pfx (this environment's own secret and key). Back both up." 'OK'
    }
    $s = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
    foreach ($req in @(@('ConnectionStrings', 'MopBoss'), @('Site', 'SharedSecret'), @('DataProtection', 'CertificatePath'), @('Media', 'Root'))) {
        $sec = $s.PSObject.Properties[$req[0]]
        if (-not $sec -or -not $sec.Value.PSObject.Properties[$req[1]] -or -not $sec.Value.($req[1])) { throw "api.settings.json has no $($req[0]):$($req[1])." }
    }
    if ($s.ConnectionStrings.MopBoss -match '<[A-Z][A-Z _,.-]+>') { throw 'api.settings.json still has placeholders in the connection string.' }
    Add-Type -AssemblyName System.Data
    $cs = New-Object System.Data.SqlClient.SqlConnectionStringBuilder([string]$s.ConnectionStrings.MopBoss)
    if ([string]$cs['Initial Catalog'] -cne $cfg.Database) { throw "api.settings.json targets '$($cs['Initial Catalog'])'; $($cfg.Label) must use $($cfg.Database). Nothing else was changed." }
    Assert-MopBossNotOther $cfg ([string]$cs['User ID']) 'SQL login'
    Assert-MopBossNotOther $cfg ([string]$s.DataProtection.CertificatePath) 'Data Protection certificate'
    Assert-MopBossNotOther $cfg ([string]$s.Media.Root) 'Media folder'
    $cs = $null
    if (-not (Test-Path $s.DataProtection.CertificatePath)) { throw "Data Protection certificate $($s.DataProtection.CertificatePath) not found." }
    New-Item -ItemType Directory -Force -Path $s.Media.Root | Out-Null
    if (-not (Test-Path $Runtime)) {
        $lines = @(
            "# Runtime settings for the Mop Boss $($cfg.Label.ToLowerInvariant()) website (read by mopboss-start.js at start).",
            'NODE_ENV=production', 'NEXT_TELEMETRY_DISABLED=1',
            "MOPBOSS_CONTENT_API=http://127.0.0.1:$ApiPort",
            "MOPBOSS_SITE_SECRET=$($s.Site.SharedSecret)",
            "MOPBOSS_CONTENT_SNAPSHOT=$Root\data\web\mopboss-content.json")
        [IO.File]::WriteAllLines($Runtime, [string[]]$lines, (New-Object Text.UTF8Encoding($false)))
        Say "Created $Runtime." 'OK'
    }
    $rt = Read-EnvFile $Runtime
    if (-not $rt.Contains('MOPBOSS_SITE_SECRET') -or $rt['MOPBOSS_SITE_SECRET'] -ne $s.Site.SharedSecret) { throw 'MOPBOSS_SITE_SECRET in web.runtime.env differs from Site:SharedSecret in api.settings.json; make them equal.' }
    if (-not $rt.Contains('MOPBOSS_CONTENT_API') -or $rt['MOPBOSS_CONTENT_API'] -ne "http://127.0.0.1:$ApiPort") { throw "web.runtime.env must have MOPBOSS_CONTENT_API=http://127.0.0.1:$ApiPort." }
    if ($rt.Contains('MOPBOSS_CONTENT_SNAPSHOT')) { Assert-MopBossNotOther $cfg ([string]$rt['MOPBOSS_CONTENT_SNAPSHOT']) 'Content snapshot' }
    $hasSmtp = $s.PSObject.Properties['Smtp'] -and $s.Smtp.Host
    $hasOverride = $s.PSObject.Properties['Smtp'] -and $s.Smtp.DevelopmentRecipientOverride
    if ($cfg.RequireTestInbox -and $hasSmtp -and -not $hasOverride) { throw 'SMTP is set without Smtp:DevelopmentRecipientOverride; the API would refuse to start.' }
    if (-not $cfg.RequireTestInbox -and $hasOverride) { throw "$($cfg.Label) must not have Smtp:DevelopmentRecipientOverride (a test inbox)." }
    if ($cfg.Name -eq 'Prod' -and -not $hasSmtp) { Say 'SMTP is not configured yet: Production refuses to start until Smtp:Host, From and To are set.' 'WARN' }
    Say 'Settings present and consistent.' 'OK'

    if ($cfg.Name -eq 'Dev') {
        Say '4. Removing the separate MopBoss-Dev-API / MopBoss-Dev-Web sites (definitions only)'
        foreach ($old in $OldSites) {
            if (Get-Website -Name $old -ErrorAction SilentlyContinue) {
                Stop-Website -Name $old -ErrorAction SilentlyContinue
                Remove-Website -Name $old
                Say "Removed IIS site $old (its folder is kept)." 'OK'
            }
        }
    } else { Say '4. (Dev only: old site definitions)' }

    Say '5. Pools, /api application and loopback bindings'
    $rootPool = $site.applicationPool
    $sharers = @(Get-ChildItem IIS:\Sites | ForEach-Object {
            $n = $_.name
            if ($n -ne $SiteName -and $_.applicationPool -eq $rootPool) { $n }
            Get-WebApplication -Site $n | Where-Object { $_.applicationPool -eq $rootPool -and $n -ne $SiteName } | ForEach-Object { "$n$($_.path)" }
        })
    if ($sharers.Count -gt 0 -or $rootPool -in 'DefaultAppPool', $ApiPool) {
        $rootPool = $cfg.SitePool
        if ($site.applicationPool -eq $rootPool) { $rootPool = "$($cfg.SitePool)-Site" }
        if (-not (Test-Path "IIS:\AppPools\$rootPool")) { New-WebAppPool -Name $rootPool | Out-Null }
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $rootPool
        Say "The site's pool was shared; the site now has its own pool $rootPool." 'WARN'
    }
    Set-PoolForCore $rootPool
    if (-not (Test-Path "IIS:\AppPools\$ApiPool")) { New-WebAppPool -Name $ApiPool | Out-Null }
    Set-PoolForCore $ApiPool -X64
    $filter = "system.applicationHost/applicationPools/add[@name='$ApiPool']/environmentVariables"
    foreach ($kv in @(@('ASPNETCORE_ENVIRONMENT', $cfg.AspNetEnvironment), @('MOPBOSS_SETTINGS_FILE', $Settings))) {
        try { Remove-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -AtElement @{ name = $kv[0] } -ErrorAction SilentlyContinue } catch { }   # absent: nothing to remove
        Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -Value @{ name = $kv[0]; value = $kv[1] }
    }
    $app = Get-WebApplication -Site $SiteName -Name 'api'
    if (-not $app) { New-WebApplication -Site $SiteName -Name 'api' -PhysicalPath $ApiPath -ApplicationPool $ApiPool | Out-Null }
    else {
        Set-ItemProperty "IIS:\Sites\$SiteName\api" -Name physicalPath -Value $ApiPath
        Set-ItemProperty "IIS:\Sites\$SiteName\api" -Name applicationPool -Value $ApiPool
    }
    if ($modules -contains 'ApplicationInitializationModule') {
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationDefaults.preloadEnabled -Value $true
        Set-ItemProperty "IIS:\Sites\$SiteName\api" -Name preloadEnabled -Value $true
    }
    foreach ($port in $ApiPort, $WebPort) {
        $others = @(Get-ChildItem IIS:\Sites | Where-Object { $_.name -ne $SiteName } | Where-Object {
                @($_.bindings.Collection | Where-Object { $_.bindingInformation -match "^(\*|127\.0\.0\.1|0\.0\.0\.0):$($port):" }).Count -gt 0 } | ForEach-Object name)
        if ($others.Count -gt 0) { throw "Port $port is bound by other IIS site(s): $($others -join ', ')." }
        if (-not (Get-WebBinding -Name $SiteName -Protocol http -IPAddress '127.0.0.1' -Port $port)) {
            New-WebBinding -Name $SiteName -Protocol http -IPAddress '127.0.0.1' -Port $port -HostHeader ''
        }
    }
    Say "Site root -> pool $rootPool (website, node); /api -> pool $ApiPool (API, $($cfg.AspNetEnvironment)); loopback 127.0.0.1:$ApiPort and :$WebPort." 'OK'

    Say '6. Access rules in IIS configuration for the site'
    $sm = New-Object Microsoft.Web.Administration.ServerManager
    $cfgApp = $sm.GetApplicationHostConfiguration()

    # Open to every address: no IP allowlist (removes one an earlier run set). Admin sign-in and MFA protect the Command Center.
    $ipSec = $cfgApp.GetSection('system.webServer/security/ipSecurity', $SiteName)
    $ipSec['allowUnlisted'] = $true
    $ipSec.GetCollection().Clear()

    $rf = $cfgApp.GetSection('system.webServer/security/requestFiltering', $SiteName)
    $rf['removeServerHeader'] = $true
    $rf.GetChildElement('requestLimits')['maxAllowedContentLength'] = [uint32]27262976   # 26 MiB: photo uploads are limited to 25 MB

    $vars = $cfgApp.GetSection('system.webServer/rewrite/allowedServerVariables', $SiteName).GetCollection()
    foreach ($v in 'HTTP_X_FORWARDED_PROTO', 'HTTP_X_FORWARDED_HOST') {
        if (-not @($vars | Where-Object { $_['name'] -eq $v }).Count) { $e = $vars.CreateElement('add'); $e['name'] = $v; $vars.Add($e) | Out-Null }
    }
    $rules = $cfgApp.GetSection('system.webServer/rewrite/rules', $SiteName).GetCollection()
    $rules.Clear()
    function Add-Rule($name, $url, $conditions, $action, $serverVariables) {
        $r = $rules.CreateElement('rule'); $r['name'] = $name; $r['stopProcessing'] = $true
        $r.GetChildElement('match')['url'] = $url
        $cs = $r.GetChildElement('conditions').GetCollection()
        foreach ($c in $conditions) { $ce = $cs.CreateElement('add'); $ce['input'] = $c[0]; $ce['pattern'] = $c[1]; if ($c.Count -gt 2) { $ce['negate'] = $c[2] }; $cs.Add($ce) | Out-Null }
        $act = $r.GetChildElement('action'); foreach ($k in $action.Keys) { $act[$k] = $action[$k] }
        if ($serverVariables) {
            $sv = $r.GetChildElement('serverVariables').GetCollection()
            foreach ($k in $serverVariables.Keys) { $se = $sv.CreateElement('set'); $se['name'] = $k; $se['value'] = $serverVariables[$k]; $sv.Add($se) | Out-Null }
        }
        $rules.Add($r) | Out-Null
    }
    $HostName = $cfg.HostName
    $allHosts = @($HostName) + @($cfg.RedirectHosts)
    $hostPattern = '^(' + (($allHosts | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')$'
    Add-Rule 'MopBoss: calls from this server' '.*' @(, @('{LOCAL_ADDR}', '^(127\.0\.0\.1|::1)$')) @{ type = 'None' } $null
    if (@($cfg.RedirectHosts).Count -gt 0) {
        $redirectPattern = '^(' + ((@($cfg.RedirectHosts) | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')$'
        Add-Rule "MopBoss: other host names to $HostName" '.*' @(, @('{HTTP_HOST}', $redirectPattern)) @{ type = 'Redirect'; url = "https://$HostName{REQUEST_URI}"; redirectType = 'Permanent'; appendQueryString = $false } $null
    }
    Add-Rule 'MopBoss: HTTPS only' '.*' @(, @('{HTTPS}', '^OFF$')) @{ type = 'Redirect'; url = "https://$HostName{REQUEST_URI}"; redirectType = 'Permanent'; appendQueryString = $false } $null
    Add-Rule "MopBoss: only this site's host names" '.*' @(, @('{HTTP_HOST}', $hostPattern, $true)) @{ type = 'CustomResponse'; statusCode = 404; statusReason = 'Not Found'; statusDescription = 'Not Found' } $null
    Add-Rule 'MopBoss: internal endpoints are not public' '^(health(/.*)?|hooks/revalidate/?|api/health(/.*)?|api/media(/.*)?)$' @() @{ type = 'CustomResponse'; statusCode = 404; statusReason = 'Not Found'; statusDescription = 'Not Found' } $null
    Add-Rule 'MopBoss: photos from the API' '^media/' @(, @('{UNENCODED_URL}', '^/media/(.*)$')) @{ type = 'Rewrite'; url = "http://127.0.0.1:$ApiPort/api/media/{C:1}"; appendQueryString = $false } @{ HTTP_X_FORWARDED_PROTO = 'https'; HTTP_X_FORWARDED_HOST = '{HTTP_HOST}' }

    $headers = $cfgApp.GetSection('system.webServer/httpProtocol', $SiteName).GetCollection('customHeaders')
    foreach ($name in 'X-Powered-By', 'X-Robots-Tag', 'Strict-Transport-Security') {
        foreach ($p in @($headers | Where-Object { $_['name'] -eq $name })) { $headers.Remove($p) }
    }
    $wanted = @()
    if ($cfg.NoIndex) { $wanted += , @('X-Robots-Tag', 'noindex, nofollow, noarchive') }
    if ($cfg.IisHsts) { $wanted += , @('Strict-Transport-Security', 'max-age=31536000') }
    foreach ($h in $wanted) { $e = $headers.CreateElement('add'); $e['name'] = $h[0]; $e['value'] = $h[1]; $headers.Add($e) | Out-Null }
    $cfgApp.GetSection('system.webServer/httpErrors', $SiteName)['existingResponse'] = 'PassThrough'

    $proxy = $cfgApp.GetSection('system.webServer/proxy')
    if (-not $proxy['enabled']) { throw 'The ARR proxy is switched off server-wide; switching it on is a server-wide change. Enable it deliberately, then run again.' }
    $sm.CommitChanges()
    $noindex = if ($cfg.NoIndex) { 'noindex' } else { 'indexable' }
    Say "Open to every address; HTTPS only, host names $($allHosts -join ', '), $noindex, internal endpoints and /media configured." 'OK'

    Say '7. Site folder web.config'
    if ((Test-Path $siteConfig) -and -not (Select-String -LiteralPath $siteConfig -SimpleMatch 'mopboss-start.js' -Quiet)) {
        $placeholder = "<?xml version=`"1.0`" encoding=`"utf-8`"?>`r`n<!-- Placeholder from Repair-MopBoss.ps1 ($stamp); the previous file is in $backup. Replaced by the first publish of the $($cfg.PublishProfile) profile. -->`r`n<configuration />`r`n"
        [IO.File]::WriteAllText($siteConfig, $placeholder, (New-Object Text.UTF8Encoding($false)))
        Say "Old web.config replaced by a placeholder (copy in $backup)." 'OK'
    } else { Say 'Site web.config is already the website''s (or absent).' }

    Say '8. File permissions and Web Deploy access'
    $rootId = Get-PoolPrincipal $rootPool
    $apiId = Get-PoolPrincipal $ApiPool
    Grant $SitePath "${rootId}:(OI)(CI)RX"
    Grant $ApiPath "${apiId}:(OI)(CI)RX"
    foreach ($id in $rootId, $apiId) { Grant $Root "${id}:(RX)"; Grant $Config "${id}:(RX)"; Grant (Join-Path $Root 'data') "${id}:(RX)" }
    Restrict $Settings; Grant $Settings "${apiId}:R"
    Restrict $Pfx; Grant $Pfx "${apiId}:R"
    Restrict $Runtime; Grant $Runtime "${rootId}:R"
    if (Get-LocalUser -Name 'mopboss-deploy' -ErrorAction SilentlyContinue) {
        foreach ($f in $Settings, $Pfx) { & icacls $f /remove:g "$env:COMPUTERNAME\mopboss-deploy" | Out-Null }   # the earlier agent design no longer needs them
    }
    Grant $s.Media.Root "${apiId}:(OI)(CI)M"
    Grant (Join-Path $Root 'data\web') "${rootId}:(OI)(CI)M"
    Grant (Join-Path $Root 'logs') "${rootId}:(RX)"
    Grant (Join-Path $Root 'logs\web') "${rootId}:(OI)(CI)M"
    Restrict (Join-Path $Root 'backups')
    Say "Website ($rootId): reads its files and web.runtime.env, writes data\web and logs\web. API ($apiId): reads its files, api.settings.json and the certificate, writes photos." 'OK'

    $wmsvc = Get-Service WMSVC -ErrorAction SilentlyContinue
    if (-not $wmsvc) { throw 'Web Management Service (WMSVC) is not installed.' }
    if ($wmsvc.Status -ne 'Running') { Start-Service WMSVC }
    $sm = New-Object Microsoft.Web.Administration.ServerManager
    $adminCfg = $sm.GetAdministrationConfiguration()
    $scopes = $adminCfg.GetSection('system.webServer/management/authorization').GetCollection('authorizationRules')
    if (-not $PublishUser) {
        $o = Get-MopBossEnvironment $cfg.Other
        $skip = @("/$SiteName", "/$($o.SiteName)") + @(@($cfg.LegacySiteName, $o.LegacySiteName) | Where-Object { $_ } | ForEach-Object { "/$_" }) + @($OldSites | ForEach-Object { "/$_" })
        # Other sites only: neither environment's site nor any application under it (e.g. /dev.mopboss513/api).
        $candidates = @($scopes | Where-Object { $sp = [string]$_['path']; -not @($skip | Where-Object { $sp -ieq $_ -or $sp -like "$_/*" }).Count } | ForEach-Object { $_.GetCollection() | ForEach-Object { [string]$_['name'] } } | Where-Object { $_ -and $_ -notlike '*\mopboss-deploy' } | Sort-Object -Unique)
        if ($candidates.Count -eq 1) { $PublishUser = $candidates[0]; Say "Publishing account taken from your other sites: $PublishUser." }
        elseif ($candidates.Count -gt 1) { throw "Several accounts publish your other sites ($($candidates -join ', ')). Run again with -PublishUser <the one you use in Visual Studio>." }
    }
    $isAdmin = $false
    if ($PublishUser) {
        $short = ($PublishUser -split '\\')[-1]
        try { $isAdmin = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction SilentlyContinue | Where-Object { ($_.Name -split '\\')[-1] -ieq $short }).Count -gt 0 }
        catch { $isAdmin = @(& net.exe localgroup Administrators 2>$null | Where-Object { ($_.Trim() -split '\\')[-1] -ieq $short }).Count -gt 0 }   # Get-LocalGroupMember fails on orphaned members
        $scope = @($scopes | Where-Object { [string]$_['path'] -ieq "/$SiteName" })
        if ($scope.Count -eq 0) { $sc = $scopes.CreateElement('scope'); $sc['path'] = "/$SiteName"; $scopes.Add($sc) | Out-Null; $scope = @($sc) }
        $members = $scope[0].GetCollection()
        if (-not @($members | Where-Object { [string]$_['name'] -ieq $PublishUser }).Count) {
            $m = $members.CreateElement('add'); $m['name'] = $PublishUser; $members.Add($m) | Out-Null
            Say "$PublishUser may now publish to $SiteName (IIS Manager Permissions)." 'OK'
        } else { Say "$PublishUser already has IIS Manager Permissions on $SiteName." }

        # Who writes the files: the delegation rule's run-as account, or the publishing Windows account itself.
        $writers = New-Object System.Collections.Generic.List[string]
        $delegation = $adminCfg.GetSection('system.webServer/management/delegation').GetCollection()
        $covering = @($delegation | Where-Object {
                $prov = @(([string]$_['providers']) -split '\s*,\s*')
                $_['enabled'] -and ($prov -contains 'contentPath' -or $prov -contains 'iisApp') })
        foreach ($r in $covering) {
            $runAs = $r.GetChildElement('runAs')
            if ([string]$runAs['identityType'] -eq 'SpecificUser' -and $runAs['userName']) { $writers.Add([string]$runAs['userName']) }
            elseif ($PublishUser -match '\\' -or (Get-LocalUser -Name $short -ErrorAction SilentlyContinue)) { $writers.Add($PublishUser) }
        }
        if (-not $isAdmin -and $covering.Count -eq 0) {
            $rule = $delegation.CreateElement('rule')
            $rule['enabled'] = $true; $rule['providers'] = 'contentPath, iisApp'; $rule['actions'] = '*'; $rule['path'] = '{userScope}'; $rule['pathType'] = 'PathPrefix'
            $rule.GetChildElement('runAs')['identityType'] = 'CurrentUser'
            $perm = $rule.GetCollection('permissions').CreateElement('user')
            $perm['name'] = '*'; $perm['isRole'] = $false; $perm['accessType'] = 'Allow'; $perm['pathType'] = 'PathPrefix'
            $rule.GetCollection('permissions').Add($perm) | Out-Null
            $delegation.Add($rule) | Out-Null
            $writers.Add($PublishUser)
            Say 'Web Deploy delegation rule added: permitted users copy content to their own sites, as themselves.' 'OK'
        }
        $sm.CommitChanges()
        foreach ($w in ($writers | Sort-Object -Unique)) {
            try { Grant $SitePath "${w}:(OI)(CI)M"; Say "$w may change files under $SitePath (Web Deploy writes as this account)." 'OK' }
            catch { Say "Could not grant $w on $SitePath ($($_.Exception.Message)); grant it Modify if publishing reports access denied." 'WARN' }
        }
        if ($isAdmin) { Say "$PublishUser is an administrator: Web Deploy needs no delegation for it." }
    } else {
        Say 'No IIS Manager Permissions found on your other sites: they are published with an administrator account, which needs nothing more.' 'OK'
    }

    Say '9. Restarting the site''s application pools and starting the site'
    foreach ($p in $rootPool, $ApiPool) {
        if ((Get-WebAppPoolState -Name $p).Value -eq 'Started') { Restart-WebAppPool -Name $p } else { Start-WebAppPool -Name $p }
    }
    # Without serverAutoStart the site stays stopped after an IIS restart or a reboot.
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name serverAutoStart -Value $true
    if ((Get-WebsiteState -Name $SiteName).Value -ne 'Started') { Start-Website -Name $SiteName }
    if ($cfg.Name -eq 'Dev' -and (Get-ChildItem IIS:\AppPools | Where-Object { $_.name -eq $OldWebPool })) {
        $users = @(Get-ChildItem IIS:\Sites | ForEach-Object { $n = $_.name; if ($_.applicationPool -eq $OldWebPool) { $n }; Get-WebApplication -Site $n | Where-Object { $_.applicationPool -eq $OldWebPool } })
        if ($users.Count -eq 0) { Remove-WebAppPool -Name $OldWebPool; Say "Removed the unused pool $OldWebPool." }
    }

    Write-Host ''
    Say "Server ready. Publish with the $($cfg.PublishProfile) profile, then: .\Repair-MopBoss.ps1 -Environment $Environment -Verify" 'OK'
    Say "Log: $transcript   Backups: $backup"
} finally {
    Stop-Transcript | Out-Null
}
