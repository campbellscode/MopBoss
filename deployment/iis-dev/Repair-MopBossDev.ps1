<#
.SYNOPSIS
  Prepares the existing IIS site dev.mopboss513 so the MopBoss-Dev publish profile in Visual Studio
  can deploy the whole application into it. Run once on the VPS as administrator; safe to run again
  (for example after editing C:\MopBoss-Dev\config\tester-ips.txt).

.DESCRIPTION
  Layout after this script and the first publish:

    Site dev.mopboss513 (C:\inetpub\sites\dev.mopboss513, https://dev.mopboss513.com)
      /       website: Next.js run by node through the ASP.NET Core Module (site's own pool)
      /api    API: ASP.NET Core child application, pool MopBoss-Dev-API (HostedDevelopment)
    C:\MopBoss-Dev\config   secrets and settings (never published): api.settings.json,
                            web.runtime.env, dataprotection.pfx, tester-ips.txt
    C:\MopBoss-Dev\data     uploaded photos (media) and the website's content snapshot (web)

  What it does, only to Mop Boss objects (production site mopboss513 and other sites are never touched):
    1. Checks IIS modules, Node.js, Web Deploy, and the dev.mopboss513 site and folder.
    2. Backs up applicationHost.config, administration.config and the site's web.config.
    3. Keeps existing settings in C:\MopBoss-Dev\config; creates only what is missing (asks for the
       SQL server and the mbdev_runtime password if api.settings.json does not exist yet).
    4. Removes the separate IIS sites MopBoss-Dev-API and MopBoss-Dev-Web if an earlier setup created
       them (site definitions only; no folder or file is deleted).
    5. Configures the site's pool for node, the MopBoss-Dev-API pool and the /api child application,
       and loopback-only bindings 127.0.0.1:5100 and 127.0.0.1:3100 on the site for the server's own
       calls (website -> content API, API -> website refresh), so no setting has to change.
    6. Puts the access rules in IIS's own configuration for the site (not in any published file):
       tester IP allowlist, HTTPS only, one host name, noindex, hidden internal endpoints, /media.
    7. Replaces the old reverse-proxy web.config in the site folder with a placeholder (backed up).
    8. File permissions for the two pools, and Web Deploy access to dev.mopboss513 for the account you
       publish your other sites with.

.PARAMETER PublishUser
  The Web Deploy account you use in Visual Studio for your other sites. Leave it out to use the
  account that already has IIS Manager Permissions on your other sites (if there is exactly one).

.PARAMETER Verify
  After publishing: read-only checks of the API and website on this server.

.EXAMPLE
  .\Repair-MopBossDev.ps1
  .\Repair-MopBossDev.ps1 -PublishUser 'SERVER\deployer'
  .\Repair-MopBossDev.ps1 -Verify
#>
[CmdletBinding()]
param(
    [string]$PublishUser,
    [string[]]$TesterIps,   # public tester address(es): replaces tester-ips.txt without asking
    [switch]$Verify
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ------------------------------------------------------------------ fixed names (development only)
$SiteName   = 'dev.mopboss513'
$SitePath   = 'C:\inetpub\sites\dev.mopboss513'
$HostName   = 'dev.mopboss513.com'
$Production = 'mopboss513'
$Root       = 'C:\MopBoss-Dev'
$ApiPool    = 'MopBoss-Dev-API'
$OldSites   = @('MopBoss-Dev-API', 'MopBoss-Dev-Web')
$OldWebPool = 'MopBoss-Dev-Web'
$ApiPort    = 5100      # loopback: the website reads content from http://127.0.0.1:5100/api/...
$WebPort    = 3100      # loopback: the API refreshes the website at http://127.0.0.1:3100/hooks/revalidate
$Node       = 'C:\Program Files\nodejs\node.exe'
$MsDeploy   = Join-Path $env:ProgramFiles 'IIS\Microsoft Web Deploy V3\msdeploy.exe'
$Admins     = '*S-1-5-32-544'
$System     = '*S-1-5-18'

$Config   = Join-Path $Root 'config'
$Settings = Join-Path $Config 'api.settings.json'
$Runtime  = Join-Path $Config 'web.runtime.env'
$Pfx      = Join-Path $Config 'dataprotection.pfx'
$Testers  = Join-Path $Config 'tester-ips.txt'
$ApiPath  = Join-Path $SitePath 'api'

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
    Set-ItemProperty $pp -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty $pp -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
    Set-ItemProperty $pp -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)
    if ($X64) { Set-ItemProperty $pp -Name enable32BitAppOnWin64 -Value $false }
}
function Invoke-Local([string]$Url) {
    $req = [Net.HttpWebRequest]::Create($Url)
    $req.AllowAutoRedirect = $false; $req.Timeout = 60000
    try { $res = $req.GetResponse() } catch [Net.WebException] { if ($_.Exception.Response) { $res = $_.Exception.Response } else { return 0 } }
    try { return [int]$res.StatusCode } finally { $res.Dispose() }
}

# ------------------------------------------------------------------ preconditions
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this in an elevated (Run as administrator) Windows PowerShell.' }
Import-Module WebAdministration
Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')

if ($Verify) {
    $fail = 0
    foreach ($check in @(
            @("http://127.0.0.1:$ApiPort/api/health/live", 'API is running'),
            @("http://127.0.0.1:$ApiPort/api/health/ready", 'API reaches MB-Dev with the expected schema'),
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
    Say '1. Checking prerequisites'
    $site = Get-Website -Name $SiteName -ErrorAction SilentlyContinue
    if (-not $site) { throw "IIS site $SiteName not found." }
    if ($site.name -eq $Production) { throw 'Refusing to touch the production site.' }
    $physical = [Environment]::ExpandEnvironmentVariables($site.physicalPath).TrimEnd('\')
    if ($physical -ne $SitePath) { throw "Site $SiteName points to $physical, expected $SitePath." }
    $modules = @(Get-WebGlobalModule | ForEach-Object Name)
    foreach ($m in 'AspNetCoreModuleV2', 'RewriteModule', 'ApplicationRequestRouting', 'IpRestrictionModule') {
        if ($modules -notcontains $m) { throw "IIS module $m is missing (.NET 10 Hosting Bundle, URL Rewrite, ARR, IP and Domain Restrictions)." }
    }
    if (-not (Test-Path $Node)) { throw "Node.js not found at $Node." }
    if (-not (Test-Path $MsDeploy)) { throw "Web Deploy not found ($MsDeploy)." }
    $https = @(Get-WebBinding -Name $SiteName -Protocol https)
    if ($https.Count -eq 0) { Say "$SiteName has no HTTPS binding; add your certificate binding for $HostName." 'WARN' }
    Say "Site $SiteName at $SitePath, pool $($site.applicationPool)." 'OK'

    Say '2. Backing up IIS configuration and the site web.config'
    $backup = Join-Path $Root "backups\repair-$stamp"
    New-Item -ItemType Directory -Force -Path $backup | Out-Null
    $inetcfg = Join-Path $env:windir 'System32\inetsrv\config'
    Copy-Item (Join-Path $inetcfg 'applicationHost.config') $backup
    if (Test-Path (Join-Path $inetcfg 'administration.config')) { Copy-Item (Join-Path $inetcfg 'administration.config') $backup }
    $siteConfig = Join-Path $SitePath 'web.config'
    if (Test-Path $siteConfig) { Copy-Item $siteConfig (Join-Path $backup 'dev.mopboss513.web.config') }
    Say "Backups in $backup." 'OK'

    Say '3. Settings and secrets (C:\MopBoss-Dev\config)'
    foreach ($sub in 'config', 'data\media', 'data\web', 'logs\web') { New-Item -ItemType Directory -Force -Path (Join-Path $Root $sub) | Out-Null }
    New-Item -ItemType Directory -Force -Path $ApiPath | Out-Null
    Restrict $Config; & icacls $Config /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" | Out-Null
    if (-not (Test-Path $Settings)) {
        if (Test-Path $Pfx) { throw "$Pfx exists without api.settings.json; restore api.settings.json from your backup first." }
        Say 'api.settings.json does not exist yet: creating it.' 'WARN'
        $sql = Read-Host 'SQL Server that hosts MB-Dev (as in your connection strings, e.g. localhost or localhost,1433)'
        $sqlPw = Read-Host -AsSecureString 'Password of the SQL login mbdev_runtime'
        $plainSql = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sqlPw))
        $csb = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
        # [string]: Read-Host output is PSObject-wrapped, which the builder's indexer rejects.
        $csb['Data Source'] = [string]$sql; $csb['Initial Catalog'] = 'MB-Dev'; $csb['User ID'] = 'mbdev_runtime'; $csb['Password'] = [string]$plainSql
        $csb['Encrypt'] = $true; $csb['TrustServerCertificate'] = $true; $csb['Application Name'] = 'MopBoss-Dev-API'
        $pfxPassword = New-Secret 32
        # -Provider: with -KeySpec and no provider, Windows may pick the smart card provider and ask for a card.
        $cert = New-SelfSignedCertificate -Subject 'CN=MopBoss-Dev Data Protection' -KeyAlgorithm RSA -KeyLength 3072 -KeySpec KeyExchange `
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
        $plainSql = $null; $csb = $null
        Say "Created $Settings and $Pfx. Back both up (password manager or encrypted store)." 'OK'
    }
    $s = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
    foreach ($req in @(@('ConnectionStrings', 'MopBoss'), @('Site', 'SharedSecret'), @('DataProtection', 'CertificatePath'), @('Media', 'Root'))) {
        $sec = $s.PSObject.Properties[$req[0]]
        if (-not $sec -or -not $sec.Value.PSObject.Properties[$req[1]] -or -not $sec.Value.($req[1])) { throw "api.settings.json has no $($req[0]):$($req[1])." }
    }
    if ($s.ConnectionStrings.MopBoss -match '<[A-Z][A-Z _,.-]+>') { throw 'api.settings.json still has placeholders in the connection string: fill in the SQL server and the mbdev_runtime password.' }
    if (-not (Test-Path $s.DataProtection.CertificatePath)) { throw "Data Protection certificate $($s.DataProtection.CertificatePath) not found." }
    New-Item -ItemType Directory -Force -Path $s.Media.Root | Out-Null
    if (-not (Test-Path $Runtime)) {
        $lines = @(
            '# Runtime settings for the Mop Boss development website (read by mopboss-start.js at start).',
            'NODE_ENV=production', 'NEXT_TELEMETRY_DISABLED=1',
            "MOPBOSS_CONTENT_API=http://127.0.0.1:$ApiPort",
            "MOPBOSS_SITE_SECRET=$($s.Site.SharedSecret)",
            "MOPBOSS_CONTENT_SNAPSHOT=$Root\data\web\mopboss-content.json")
        [IO.File]::WriteAllLines($Runtime, [string[]]$lines, (New-Object Text.UTF8Encoding($false)))
        Say "Created $Runtime." 'OK'
    }
    $rt = Read-EnvFile $Runtime
    if (-not $rt.Contains('MOPBOSS_SITE_SECRET') -or $rt['MOPBOSS_SITE_SECRET'] -ne $s.Site.SharedSecret) { throw 'MOPBOSS_SITE_SECRET in web.runtime.env differs from Site:SharedSecret in api.settings.json; make them equal.' }
    if (-not $rt.Contains('MOPBOSS_CONTENT_API')) { throw "web.runtime.env has no MOPBOSS_CONTENT_API (expected http://127.0.0.1:$ApiPort)." }
    if ($s.PSObject.Properties['Smtp'] -and $s.Smtp.Host -and -not $s.Smtp.DevelopmentRecipientOverride) { throw 'SMTP is set without Smtp:DevelopmentRecipientOverride; the API would refuse to start.' }

    # Tester addresses: tester-ips.txt, else the allowlist already in the site, else ask.
    # Only public addresses count: IIS sees each visitor's public address, never a home-network one.
    function Test-PrivateIp([Net.IPAddress]$a) {
        $b = $a.GetAddressBytes()
        if ($a.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork) {
            return ($b[0] -eq 10 -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168) -or ($b[0] -eq 169 -and $b[1] -eq 254))
        }
        return ($a.IsIPv6LinkLocal -or $a.IsIPv6SiteLocal -or (($b[0] -band 0xFE) -eq 0xFC))
    }
    function Write-Testers([string[]]$Addresses) {
        $head = @('# Tester addresses allowed to open https://dev.mopboss513.com (one per line).',
                  '# A single public address (203.0.113.7) or a network with its mask (203.0.113.0 255.255.255.0).',
                  '# After editing, run Repair-MopBossDev.ps1 again.')
        [IO.File]::WriteAllLines($Testers, [string[]]($head + $Addresses), (New-Object Text.UTF8Encoding($false)))
        Say "Saved $Testers with $($Addresses.Count) address(es)." 'OK'
    }
    function Read-Testers {
        $list = New-Object System.Collections.Generic.List[object]
        foreach ($line in Get-Content -LiteralPath $Testers) {
            $t = ($line -replace '#.*$', '').Trim()
            if (-not $t) { continue }
            $parts = $t -split '\s+'
            $ip = $null; $mask = $null
            if (-not [Net.IPAddress]::TryParse($parts[0], [ref]$ip)) { throw "tester-ips.txt: '$($parts[0])' is not an IP address." }
            if ($parts.Count -gt 1 -and -not [Net.IPAddress]::TryParse($parts[1], [ref]$mask)) { throw "tester-ips.txt: '$($parts[1])' is not a subnet mask." }
            if ($ip.ToString() -in '0.0.0.0', '::' -or ($mask -and $mask.ToString() -eq '0.0.0.0')) { throw 'tester-ips.txt may not allow every address.' }
            if (Test-PrivateIp $ip) { Say "Ignoring $($ip.ToString()) in tester-ips.txt: a home-network address, not what the server sees." 'WARN'; continue }
            $list.Add(@($ip.ToString(), $(if ($mask) { $mask.ToString() } else { $null })))
        }
        return , $list
    }
    function Request-Testers {
        $answer = Read-Host 'PUBLIC IP address(es) allowed to open https://dev.mopboss513.com, comma separated (on your PC, search "what is my IP")'
        return , [string[]]@(([string]$answer) -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }
    if ($TesterIps) { Write-Testers ([string[]]@($TesterIps | ForEach-Object { ([string]$_) -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })) }
    if (-not (Test-Path $Testers)) {
        $found = @()
        if (Test-Path $siteConfig) {
            try { [xml]$oldConfig = Get-Content -LiteralPath $siteConfig -Raw; $found = @($oldConfig.SelectNodes('//ipSecurity/add[@allowed!="false"]') | ForEach-Object { ($_.ipAddress + ' ' + $_.subnetMask).Trim() }) } catch { $found = @() }
        }
        $found = @($found | Where-Object { $_ -and $_ -notmatch '^(127\.0\.0\.1|::1)\b' })
        if ($found.Count -eq 0) { $found = Request-Testers }
        Write-Testers ([string[]]$found)
    }
    $allow = Read-Testers
    if ($allow.Count -eq 0) {
        Say 'tester-ips.txt has no public address yet.' 'WARN'
        Write-Testers (Request-Testers)
        $allow = Read-Testers
    }
    if ($allow.Count -eq 0) { throw 'tester-ips.txt lists no public addresses: refusing to publish an open (or fully closed) site.' }
    Say "Settings present and consistent; $($allow.Count) tester address(es)." 'OK'

    Say '4. Removing the separate MopBoss-Dev-API / MopBoss-Dev-Web sites (definitions only)'
    foreach ($old in $OldSites) {
        if (Get-Website -Name $old -ErrorAction SilentlyContinue) {
            Stop-Website -Name $old -ErrorAction SilentlyContinue
            Remove-Website -Name $old
            Say "Removed IIS site $old (its folder is kept)." 'OK'
        }
    }

    Say '5. Pools, /api application and loopback bindings'
    $rootPool = $site.applicationPool
    $sharers = @(Get-ChildItem IIS:\Sites | ForEach-Object {
            $n = $_.name
            if ($n -ne $SiteName -and $_.applicationPool -eq $rootPool) { $n }
            Get-WebApplication -Site $n | Where-Object { $_.applicationPool -eq $rootPool -and $n -ne $SiteName } | ForEach-Object { "$n$($_.path)" }
        })
    if ($sharers.Count -gt 0 -or $rootPool -in 'DefaultAppPool', $ApiPool) {
        $rootPool = 'MopBoss-Dev'
        if ($site.applicationPool -eq $rootPool) { $rootPool = 'MopBoss-Dev-Site' }
        if (-not (Test-Path "IIS:\AppPools\$rootPool")) { New-WebAppPool -Name $rootPool | Out-Null }
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $rootPool
        Say "The site's pool was shared; the site now has its own pool $rootPool." 'WARN'
    }
    Set-PoolForCore $rootPool
    if (-not (Test-Path "IIS:\AppPools\$ApiPool")) { New-WebAppPool -Name $ApiPool | Out-Null }
    Set-PoolForCore $ApiPool -X64
    $filter = "system.applicationHost/applicationPools/add[@name='$ApiPool']/environmentVariables"
    foreach ($kv in @(@('ASPNETCORE_ENVIRONMENT', 'HostedDevelopment'), @('MOPBOSS_SETTINGS_FILE', $Settings))) {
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
    Say "Site root -> pool $rootPool (website, node); /api -> pool $ApiPool (API, HostedDevelopment); loopback 127.0.0.1:$ApiPort and :$WebPort." 'OK'

    Say '6. Access rules in IIS configuration for the site'
    $sm = New-Object Microsoft.Web.Administration.ServerManager
    $cfg = $sm.GetApplicationHostConfiguration()

    $ipSec = $cfg.GetSection('system.webServer/security/ipSecurity', $SiteName)
    $ipSec['allowUnlisted'] = $false
    $ipSec['denyAction'] = 'NotFound'
    $ips = $ipSec.GetCollection(); $ips.Clear()
    foreach ($a in @(@('127.0.0.1', $null), @('::1', $null)) + $allow.ToArray()) {
        $e = $ips.CreateElement('add'); $e['ipAddress'] = $a[0]; if ($a[1]) { $e['subnetMask'] = $a[1] }; $e['allowed'] = $true; $ips.Add($e) | Out-Null
    }

    $rf = $cfg.GetSection('system.webServer/security/requestFiltering', $SiteName)
    $rf['removeServerHeader'] = $true
    $rf.GetChildElement('requestLimits')['maxAllowedContentLength'] = [uint32]27262976   # 26 MiB: photo uploads are limited to 25 MB

    $vars = $cfg.GetSection('system.webServer/rewrite/allowedServerVariables', $SiteName).GetCollection()
    foreach ($v in 'HTTP_X_FORWARDED_PROTO', 'HTTP_X_FORWARDED_HOST') {
        if (-not @($vars | Where-Object { $_['name'] -eq $v }).Count) { $e = $vars.CreateElement('add'); $e['name'] = $v; $vars.Add($e) | Out-Null }
    }
    $rules = $cfg.GetSection('system.webServer/rewrite/rules', $SiteName).GetCollection()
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
    $hostPattern = '^' + [regex]::Escape($HostName) + '$'
    Add-Rule 'MopBoss: calls from this server' '.*' @(, @('{LOCAL_ADDR}', '^(127\.0\.0\.1|::1)$')) @{ type = 'None' } $null
    Add-Rule 'MopBoss: HTTPS only' '.*' @(, @('{HTTPS}', '^OFF$')) @{ type = 'Redirect'; url = "https://$HostName{REQUEST_URI}"; redirectType = 'Permanent'; appendQueryString = $false } $null
    Add-Rule 'MopBoss: only the development host name' '.*' @(, @('{HTTP_HOST}', $hostPattern, $true)) @{ type = 'CustomResponse'; statusCode = 404; statusReason = 'Not Found'; statusDescription = 'Not Found' } $null
    Add-Rule 'MopBoss: internal endpoints are not public' '^(health(/.*)?|hooks/revalidate/?|api/health(/.*)?|api/media(/.*)?)$' @() @{ type = 'CustomResponse'; statusCode = 404; statusReason = 'Not Found'; statusDescription = 'Not Found' } $null
    Add-Rule 'MopBoss: photos from the API' '^media/' @(, @('{UNENCODED_URL}', '^/media/(.*)$')) @{ type = 'Rewrite'; url = "http://127.0.0.1:$ApiPort/api/media/{C:1}"; appendQueryString = $false } @{ HTTP_X_FORWARDED_PROTO = 'https'; HTTP_X_FORWARDED_HOST = '{HTTP_HOST}' }

    $headers = $cfg.GetSection('system.webServer/httpProtocol', $SiteName).GetCollection('customHeaders')
    $powered = @($headers | Where-Object { $_['name'] -eq 'X-Powered-By' })
    foreach ($p in $powered) { $headers.Remove($p) }
    foreach ($h in @(@('X-Robots-Tag', 'noindex, nofollow, noarchive'), @('Strict-Transport-Security', 'max-age=31536000'))) {
        $existing = @($headers | Where-Object { $_['name'] -eq $h[0] })
        if ($existing.Count -gt 0) { $existing[0]['value'] = $h[1] } else { $e = $headers.CreateElement('add'); $e['name'] = $h[0]; $e['value'] = $h[1]; $headers.Add($e) | Out-Null }
    }
    $cfg.GetSection('system.webServer/httpErrors', $SiteName)['existingResponse'] = 'PassThrough'

    $proxy = $cfg.GetSection('system.webServer/proxy')
    if (-not $proxy['enabled']) { $proxy['enabled'] = $true; Say 'ARR proxy enabled (server-wide switch; only sites with proxy rules use it).' 'WARN' }
    $sm.CommitChanges()
    Say 'Tester allowlist, HTTPS only, host name, noindex, internal endpoints and /media configured for the site.' 'OK'

    Say '7. Site folder web.config'
    if ((Test-Path $siteConfig) -and -not (Select-String -LiteralPath $siteConfig -SimpleMatch 'mopboss-start.js' -Quiet)) {
        $placeholder = "<?xml version=`"1.0`" encoding=`"utf-8`"?>`r`n<!-- Placeholder from Repair-MopBossDev.ps1 ($stamp); the previous file is in $backup. Replaced by the first publish of the MopBoss-Dev profile. -->`r`n<configuration />`r`n"
        [IO.File]::WriteAllText($siteConfig, $placeholder, (New-Object Text.UTF8Encoding($false)))
        Say "Old reverse-proxy web.config replaced by a placeholder (copy in $backup)." 'OK'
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
    Restrict $Testers
    if (Get-LocalUser -Name 'mopboss-deploy' -ErrorAction SilentlyContinue) {
        foreach ($f in $Settings, $Pfx) { & icacls $f /remove:g "$env:COMPUTERNAME\mopboss-deploy" | Out-Null }   # the earlier agent design no longer needs them
    }
    Grant $s.Media.Root "${apiId}:(OI)(CI)M"
    Grant (Join-Path $Root 'data\web') "${rootId}:(OI)(CI)M"
    Grant (Join-Path $Root 'logs') "${rootId}:(RX)"
    Grant (Join-Path $Root 'logs\web') "${rootId}:(OI)(CI)M"
    Say "Website ($rootId): reads its files and web.runtime.env, writes data\web and logs\web. API ($apiId): reads its files, api.settings.json and the certificate, writes photos." 'OK'

    $wmsvc = Get-Service WMSVC -ErrorAction SilentlyContinue
    if (-not $wmsvc) { throw 'Web Management Service (WMSVC) is not installed.' }
    if ($wmsvc.Status -ne 'Running') { Start-Service WMSVC }
    $sm = New-Object Microsoft.Web.Administration.ServerManager
    $adminCfg = $sm.GetAdministrationConfiguration()
    $scopes = $adminCfg.GetSection('system.webServer/management/authorization').GetCollection('authorizationRules')
    if (-not $PublishUser) {
        $skip = @("/$SiteName", "/$Production") + @($OldSites | ForEach-Object { "/$_" })
        $candidates = @($scopes | Where-Object { $skip -notcontains [string]$_['path'] } | ForEach-Object { $_.GetCollection() | ForEach-Object { [string]$_['name'] } } | Where-Object { $_ -and $_ -notlike '*\mopboss-deploy' } | Sort-Object -Unique)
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

    Say '9. Restarting the site''s application pools'
    foreach ($p in $rootPool, $ApiPool) {
        if ((Get-WebAppPoolState -Name $p).Value -eq 'Started') { Restart-WebAppPool -Name $p } else { Start-WebAppPool -Name $p }
    }
    if ((Get-WebsiteState -Name $SiteName).Value -ne 'Started') { Start-Website -Name $SiteName }
    if (Get-ChildItem IIS:\AppPools | Where-Object { $_.name -eq $OldWebPool }) {
        $users = @(Get-ChildItem IIS:\Sites | ForEach-Object { $n = $_.name; if ($_.applicationPool -eq $OldWebPool) { $n }; Get-WebApplication -Site $n | Where-Object { $_.applicationPool -eq $OldWebPool } })
        if ($users.Count -eq 0) { Remove-WebAppPool -Name $OldWebPool; Say "Removed the unused pool $OldWebPool." }
    }

    Write-Host ''
    Say 'Server ready. In Visual Studio: MopBoss.Server > Publish > MopBoss-Dev > Publish (with your usual Web Deploy account).' 'OK'
    Say 'Afterwards: .\Repair-MopBossDev.ps1 -Verify' 'OK'
    Say "Log: $transcript   Backups: $backup"
} finally {
    Stop-Transcript | Out-Null
}
