<#
.SYNOPSIS
  One-time (and repeatable) server setup for the Mop Boss hosted development site. Administrator only.

.DESCRIPTION
  Prepares IIS on the VPS so the MopBoss-Dev publish profile in Visual Studio can deploy the whole
  application with Web Deploy. Run each step once, in order, from an elevated Windows PowerShell 5.1
  window in the folder that holds this script. The default step is Preflight, which changes nothing.
  Every step only touches Mop Boss objects:

    Preflight   Read-only report: IIS features and modules, .NET 10 Hosting Bundle, Node.js,
                Web Deploy and the Web Management Service, port conflicts, the existing
                dev.mopboss513 site and its HTTPS binding, ARR proxy state, the deploy account, firewall.
    Folders     C:\MopBoss-Dev and its sub-folders with explicit permissions (inheritance off).
    Settings    config\api.settings.json, config\web.runtime.env (generated site secret) and the
                Data Protection certificate config\dataprotection.pfx (generated if missing).
                Existing files are never overwritten.
    ApiSite     Application pool MopBoss-Dev-API (no managed code, always running, environment
                HostedDevelopment, settings file) and site MopBoss-Dev-API on 127.0.0.1:5100.
    WebSite     Application pool MopBoss-Dev-Web (no managed code, always running) and site
                MopBoss-Dev-Web on 127.0.0.1:3100: node.exe run by the ASP.NET Core Module.
    Proxy       The dev.mopboss513 site's web.config from templates\proxy.web.config and
                config\tester-ips.txt; unlocks ipSecurity and two rewrite server variables for
                that site only. Previous web.config is backed up to backups\proxy.
    WebDeploy   Lets the deploy account publish to MopBoss-Dev-API and MopBoss-Dev-Web (IIS Manager
                Permissions on those two sites only) and makes sure Web Deploy lets non-administrators
                copy content, as themselves, to the sites they are permitted on.

.EXAMPLE
  .\Install-MopBossDev.ps1                       # preflight only
  .\Install-MopBossDev.ps1 -Step Folders
  .\Install-MopBossDev.ps1 -Step Proxy           # also after editing config\tester-ips.txt
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('Preflight', 'Folders', 'Settings', 'ApiSite', 'WebSite', 'Proxy', 'WebDeploy')]
    [string]$Step = 'Preflight',
    [string]$Root,
    [string]$DeployAccount = 'mopboss-deploy',
    [switch]$EnableArrProxy
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force
$config = Get-MbConfig -Root $Root
$R = $config.Root
$PoolIdentity = "IIS AppPool\$($config.ApiPool)"
$WebIdentity = "IIS AppPool\$($config.WebPool)"
$Admins = '*S-1-5-32-544'
$System = '*S-1-5-18'
$MsDeploy = Join-Path $env:ProgramFiles 'IIS\Microsoft Web Deploy V3\msdeploy.exe'

function Assert-Admin {
    $id = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not $id.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Step $Step needs an elevated (Run as administrator) PowerShell." }
}
function Say([string]$m, [string]$level = 'INFO') { Write-MbLog $m $level }
function Set-Acl2([string]$Path, [string[]]$Grants, [switch]$Reset) {
    <# icacls wrapper: optionally removes inherited and existing entries, then grants. #>
    if (-not $PSCmdlet.ShouldProcess($Path, "Permissions: $($Grants -join ', ')")) { return }
    if ($Reset) { & icacls $Path /inheritance:r /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" | Out-Null; if ($LASTEXITCODE) { throw "icacls failed on $Path" } }
    foreach ($g in $Grants) { & icacls $Path /grant $g | Out-Null; if ($LASTEXITCODE) { throw "icacls /grant $g failed on $Path" } }
}
function Render([string]$Template, [hashtable]$Values) {
    $text = Get-Content -LiteralPath (Join-Path $PSScriptRoot "templates\$Template") -Raw
    foreach ($k in $Values.Keys) { $text = $text.Replace("{{$k}}", [string]$Values[$k]) }
    if ($text -match '\{\{[A-Z_]+\}\}') { throw "Template $Template still has a placeholder: $($Matches[0])." }
    return $text
}
function New-Secret([int]$Bytes = 48) {
    $b = New-Object byte[] $Bytes
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    return ([Convert]::ToBase64String($b)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}
function Import-IisModule {
    Import-Module WebAdministration -ErrorAction Stop
}
function Set-LoopbackSite([string]$SiteName, [string]$Pool, [int]$Port, [string]$Folder) {
    <# Creates the site on http://127.0.0.1:<Port> only, or checks that an existing one matches. #>
    $existing = Get-Website -Name $SiteName -ErrorAction SilentlyContinue
    if (-not $existing) {
        if ($PSCmdlet.ShouldProcess($SiteName, "Create site on 127.0.0.1:$Port")) {
            New-Website -Name $SiteName -PhysicalPath $Folder -ApplicationPool $Pool -IPAddress '127.0.0.1' -Port $Port -HostHeader '' | Out-Null
        }
    } else {
        $b = @(Get-WebBinding -Name $SiteName)
        if ($b.Count -ne 1 -or $b[0].bindingInformation -ne "127.0.0.1:${Port}:" -or $existing.physicalPath -ne $Folder) {
            throw "Site $SiteName exists with unexpected bindings or folder; fix it by hand (expected http 127.0.0.1:$Port, $Folder)."
        }
    }
    if ((Get-WebGlobalModule | ForEach-Object Name) -contains 'ApplicationInitializationModule') {
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationDefaults.preloadEnabled -Value $true
    }
}
function Set-NoManagedPool([string]$Pool) {
    <# No managed code, application pool identity, always running, never recycled on a timer. #>
    if (-not (Test-Path "IIS:\AppPools\$Pool")) {
        if ($PSCmdlet.ShouldProcess($Pool, 'Create application pool')) { New-WebAppPool -Name $Pool | Out-Null }
    }
    $pp = "IIS:\AppPools\$Pool"
    Set-ItemProperty $pp -Name managedRuntimeVersion -Value ''
    Set-ItemProperty $pp -Name startMode -Value 'AlwaysRunning'
    Set-ItemProperty $pp -Name processModel.identityType -Value 'ApplicationPoolIdentity'
    Set-ItemProperty $pp -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty $pp -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
    Set-ItemProperty $pp -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)
}

switch ($Step) {

'Preflight' {
    $issues = 0
    function Check([bool]$ok, [string]$good, [string]$bad, [switch]$Warn) {
        if ($ok) { Say $good 'OK' } elseif ($Warn) { Say $bad 'WARN' } else { Say $bad 'FAIL'; $script:issues++ }
    }
    $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Check $elevated 'Running elevated.' 'Not elevated: IIS checks are limited. Run as administrator.' -Warn
    Check ([bool](Get-Service W3SVC -ErrorAction SilentlyContinue)) 'IIS (W3SVC) is installed.' 'IIS is not installed.'
    if ($elevated -and (Get-Service W3SVC -ErrorAction SilentlyContinue)) {
        Import-IisModule
        $modules = @(Get-WebGlobalModule | ForEach-Object Name)
        Check ($modules -contains 'RewriteModule') 'URL Rewrite is installed.' 'URL Rewrite 2.1 is missing.'
        Check ($modules -contains 'ApplicationRequestRouting') 'Application Request Routing is installed.' 'Application Request Routing 3.0 is missing.'
        Check ($modules -contains 'AspNetCoreModuleV2') 'ASP.NET Core Module V2 is installed.' '.NET 10 Hosting Bundle (ASP.NET Core Module V2) is missing.'
        Check ($modules -contains 'IpRestrictionModule') 'IP and Domain Restrictions is installed.' 'IIS feature "IP and Domain Restrictions" (Web-IP-Security) is missing; the allowlist cannot work.'
        Check ($modules -contains 'ApplicationInitializationModule') 'Application Initialization is installed (API starts with IIS).' 'Application Initialization (Web-AppInit) is missing: the API (and its email worker) starts only on the first request.' -Warn
        $arr = (Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/proxy' -Name enabled -ErrorAction SilentlyContinue).Value
        Check ($arr -eq $true) 'ARR proxy is enabled.' 'ARR proxy is disabled (server-wide setting). Run -Step Proxy -EnableArrProxy to enable it.' -Warn
        $site = Get-Website -Name $config.ProxySite -ErrorAction SilentlyContinue
        Check ([bool]$site) "Site $($config.ProxySite) exists." "Site $($config.ProxySite) not found."
        if ($site) {
            Check ($site.physicalPath -ieq (Split-Path $config.ProxyWebConfig)) "Its folder is $($site.physicalPath)." "Its folder is $($site.physicalPath), expected $(Split-Path $config.ProxyWebConfig)."
            $https = @(Get-WebBinding -Name $config.ProxySite -Protocol https)
            Check ($https.Count -gt 0) 'It has an HTTPS binding.' 'It has no HTTPS binding yet (see README section 3).'
            foreach ($b in $https) {
                $hash = $b.certificateHash
                if ($hash) {
                    $cert = Get-ChildItem "Cert:\LocalMachine\$($b.certificateStoreName)\$hash" -ErrorAction SilentlyContinue
                    if ($cert) { Check ($cert.NotAfter -gt (Get-Date).AddDays(14)) "HTTPS certificate valid until $($cert.NotAfter.ToString('yyyy-MM-dd')) ($($cert.Subject))." "HTTPS certificate expires $($cert.NotAfter.ToString('yyyy-MM-dd'))." -Warn }
                }
            }
            Check ($site.applicationPool -eq 'MopBoss-Dev') 'It runs in application pool MopBoss-Dev.' "It runs in application pool $($site.applicationPool)." -Warn
        }
        foreach ($port in $config.ApiPort, $config.WebPort) {
            $owners = @(Get-WebBinding | Where-Object { $_.bindingInformation -match ":$($port):" } | ForEach-Object { $_.ItemXPath -replace ".*name='([^']+)'.*", '$1' } | Where-Object { $_ -notin $config.ApiSite, $config.WebSite })
            Check ($owners.Count -eq 0) "No other IIS site binds port $port." "Port $port is bound by IIS site(s): $($owners -join ', ')."
        }
    }
    $dotnet = @(& $config.DotNet --list-runtimes 2>$null | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 10\.' })
    Check ($dotnet.Count -gt 0) "ASP.NET Core 10 runtime: $($dotnet[-1])" 'ASP.NET Core 10 runtime missing (.NET 10 Hosting Bundle).'
    $nodeVersion = if (Test-Path $config.Node) { (& $config.Node --version) } else { '' }
    Check ($nodeVersion -match '^v(2[2-9]|[3-9]\d)\.') "Node.js $nodeVersion" "Node.js 22 LTS or later not found at $($config.Node)."
    Check (Test-Path $MsDeploy) 'Web Deploy is installed.' "Web Deploy 3.6 or later not found ($MsDeploy)."
    $wmsvc = Get-Service WMSVC -ErrorAction SilentlyContinue
    Check ([bool]$wmsvc -and $wmsvc.Status -eq 'Running') 'Web Management Service (WMSVC) is running.' 'Web Management Service (WMSVC) is not installed or not running.'
    $wm = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\WebManagement\Server' -ErrorAction SilentlyContinue
    $remote = $wm -and ($wm.PSObject.Properties.Name -contains 'EnableRemoteManagement') -and $wm.EnableRemoteManagement -eq 1
    Check $remote 'Web Management Service accepts remote connections.' 'Web Management Service does not accept remote connections (IIS Manager > server > Management Service).'
    foreach ($port in $config.ApiPort, $config.WebPort) {
        $l = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
        $mine = $false
        if ($l.Count -gt 0) {
            $p = Get-Process -Id $l[0].OwningProcess -ErrorAction SilentlyContinue
            $mine = $p -and ($p.ProcessName -in 'node', 'System', 'w3wp')
        }
        $owner = if ($l.Count -gt 0) { $l[0].OwningProcess } else { $null }
        Check ($l.Count -eq 0 -or $mine) "Port $port is free (or ours)." "Port $port is already used by process $owner."
        $open = @(Get-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -ErrorAction SilentlyContinue | Where-Object { ($_ | Get-NetFirewallPortFilter).LocalPort -contains [string]$port })
        $rule = if ($open.Count -gt 0) { $open[0].DisplayName } else { $null }
        Check ($open.Count -eq 0) "No inbound firewall rule opens port $port." "Firewall rule '$rule' opens internal port $port."
    }
    $acct = Get-LocalUser -Name $DeployAccount -ErrorAction SilentlyContinue
    Check ([bool]$acct) "Deploy account $DeployAccount exists." "Local account $DeployAccount does not exist (see README section 3)."
    if ($acct) {
        $isAdmin = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*\$DeployAccount" }).Count -gt 0
        Check (-not $isAdmin) 'Deploy account is not an administrator.' 'Deploy account is a member of Administrators: remove it.'
    }
    if ($issues -gt 0) { Say "$issues problem(s) to fix before installing." 'FAIL'; exit 1 }
    Say 'Preflight passed.' 'OK'
}

'Folders' {
    Assert-Admin
    if (-not (Get-LocalUser -Name $DeployAccount -ErrorAction SilentlyContinue)) { throw "Create the local account $DeployAccount first (README)." }
    $D = "$env:COMPUTERNAME\$DeployAccount"
    foreach ($sub in 'api', 'web', 'config', 'state', 'data\media', 'data\web', 'logs\web', 'backups\proxy') {
        New-Item -ItemType Directory -Force -Path (Join-Path $R $sub) | Out-Null
    }
    Set-Acl2 $R @("${D}:(RX)") -Reset                                     # deploy: traverse and read the root only
    foreach ($m in 'api', 'web') { Set-Acl2 (Join-Path $R $m) @("${D}:(OI)(CI)M") }   # Web Deploy copies as this account
    Say "Folders under $R created; inherited permissions removed; deploy account may change api and web only." 'OK'
}

'Settings' {
    Assert-Admin
    $settings = $config.Paths.ApiSettings
    $runtime = $config.Paths.WebRuntime
    $pfx = Join-Path $R 'config\dataprotection.pfx'
    $ips = Join-Path $R 'config\tester-ips.txt'
    if (-not (Test-Path $settings)) {
        $secret = New-Secret 48
        $pfxPassword = New-Secret 32
        if (-not (Test-Path $pfx)) {
            $cert = New-SelfSignedCertificate -Subject 'CN=MopBoss-Dev Data Protection' -KeyAlgorithm RSA -KeyLength 3072 -KeySpec KeyExchange `
                -KeyExportPolicy Exportable -KeyUsage KeyEncipherment, DataEncipherment -CertStoreLocation 'Cert:\LocalMachine\My' -NotAfter (Get-Date).AddYears(10)
            try {
                Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString $pfxPassword -AsPlainText -Force) | Out-Null
            } finally { Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($cert.Thumbprint)" -DeleteKey }
            Say "Data Protection certificate created: $pfx (thumbprint $($cert.Thumbprint), valid 10 years). Back up the PFX and its password (README)." 'OK'
        } else { throw "$pfx exists but api.settings.json does not: put its password into api.settings.json yourself (from the template)." }
        $json = Render 'api.settings.template.json' @{ ROOT = $R.Replace('\', '\\'); GENERATED_SITE_SECRET = $secret; GENERATED_PFX_PASSWORD = $pfxPassword }
        Set-Content -LiteralPath $settings -Value $json -Encoding UTF8
        if (-not (Test-Path $runtime)) {
            Set-Content -LiteralPath $runtime -Value (Render 'web.runtime.template.env' @{ ROOT = $R; API_PORT = $config.ApiPort; WEB_PORT = $config.WebPort; GENERATED_SITE_SECRET = $secret }) -Encoding UTF8
        }
        Say "Created $settings and $runtime with a new shared site secret. Now edit the SQL server, the mbdev_runtime password and (optionally) SMTP in api.settings.json." 'OK'
    } else { Say "$settings exists; left unchanged." }
    if (-not (Test-Path $ips)) {
        Set-Content -LiteralPath $ips -Encoding ASCII -Value @(
            '# Tester addresses allowed to open https://dev.mopboss513.com (one per line).',
            '# A single address (203.0.113.7) or a network with its mask (203.0.113.0 255.255.255.0).',
            '# After editing, run: .\Install-MopBossDev.ps1 -Step Proxy')
        Say "Created ${ips}: add the tester addresses, then run -Step Proxy." 'WARN'
    }
    # Permissions: administrators, and each site's own pool for its own settings (granted by the
    # ApiSite and WebSite steps); nobody else. The deploy account never reads them.
    foreach ($f in $settings, $pfx, $runtime, $ips) { if (Test-Path $f) { & icacls $f /inheritance:r /grant:r "${Admins}:F" "${System}:F" | Out-Null } }
    Import-Module WebAdministration -ErrorAction SilentlyContinue
    if ((Get-Command Get-WebAppPoolState -ErrorAction SilentlyContinue) -and (Test-Path "IIS:\AppPools\$($config.ApiPool)")) {
        & icacls $settings /grant "${PoolIdentity}:R" | Out-Null; & icacls $pfx /grant "${PoolIdentity}:R" | Out-Null
    }
    if ((Get-Command Get-WebAppPoolState -ErrorAction SilentlyContinue) -and (Test-Path "IIS:\AppPools\$($config.WebPool)") -and (Test-Path $runtime)) {
        & icacls $runtime /grant "${WebIdentity}:R" | Out-Null
    }
    # Validate without printing values.
    $raw = Get-Content -LiteralPath $settings -Raw
    $left = [regex]::Matches($raw, '<[A-Z][A-Z _,.-]+>') | ForEach-Object Value | Select-Object -Unique
    if ($left) { Say "api.settings.json still has placeholders to fill in: $($left -join ', ')." 'WARN' } else { Say 'api.settings.json has no placeholders left.' 'OK' }
    $s = $raw | ConvertFrom-Json
    $rt = Read-MbRuntimeEnv $runtime
    if ($rt['MOPBOSS_SITE_SECRET'] -ne $s.Site.SharedSecret) { Say 'MOPBOSS_SITE_SECRET in web.runtime.env differs from Site:SharedSecret: content refresh and preview will fail.' 'FAIL' }
    if ($s.Smtp.Host -and -not $s.Smtp.DevelopmentRecipientOverride) { Say 'SMTP is set without Smtp:DevelopmentRecipientOverride: the API will refuse to start (by design).' 'FAIL' }
}

'ApiSite' {
    Assert-Admin; Import-IisModule
    $pool = $config.ApiPool; $siteName = $config.ApiSite
    Set-NoManagedPool $pool
    $filter = "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables"
    foreach ($kv in @(@('ASPNETCORE_ENVIRONMENT', $config.AspNetEnvironment), @('MOPBOSS_SETTINGS_FILE', $config.Paths.ApiSettings))) {
        Remove-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -AtElement @{ name = $kv[0] } -ErrorAction SilentlyContinue
        Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -Value @{ name = $kv[0]; value = $kv[1] }
    }
    Set-LoopbackSite $siteName $pool $config.ApiPort $config.Paths.Api
    & icacls $config.Paths.Api /grant "${PoolIdentity}:(OI)(CI)RX" | Out-Null
    & icacls (Join-Path $R 'data\media') /grant "${PoolIdentity}:(OI)(CI)M" | Out-Null
    & icacls $R /grant "${PoolIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'config') /grant "${PoolIdentity}:(RX)" | Out-Null
    foreach ($f in $config.Paths.ApiSettings, (Join-Path $R 'config\dataprotection.pfx')) { if (Test-Path $f) { & icacls $f /grant "${PoolIdentity}:R" | Out-Null } }
    Say "Pool $pool (HostedDevelopment, settings file, always running) and site $siteName on http://127.0.0.1:$($config.ApiPort) are ready." 'OK'
}

'WebSite' {
    Assert-Admin; Import-IisModule
    $modules = @(Get-WebGlobalModule | ForEach-Object Name)
    if ($modules -notcontains 'AspNetCoreModuleV2') { throw 'The ASP.NET Core Module V2 (.NET 10 Hosting Bundle) is required.' }
    if (-not (Test-Path $config.Node)) { throw "Node.js not found at $($config.Node)." }
    if (-not (Test-Path $config.Paths.WebRuntime)) { throw "Run -Step Settings first ($($config.Paths.WebRuntime) is missing)." }
    $pool = $config.WebPool; $siteName = $config.WebSite
    Set-NoManagedPool $pool
    Set-LoopbackSite $siteName $pool $config.WebPort $config.Paths.Web
    # The website (node, started by IIS as the pool identity) reads its program and its settings,
    # writes its content snapshot and its logs; nothing else.
    & icacls $config.Paths.Web /grant "${WebIdentity}:(OI)(CI)RX" | Out-Null
    & icacls $R /grant "${WebIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'config') /grant "${WebIdentity}:(RX)" | Out-Null
    & icacls $config.Paths.WebRuntime /grant "${WebIdentity}:R" | Out-Null
    & icacls (Join-Path $R 'data') /grant "${WebIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'data\web') /grant "${WebIdentity}:(OI)(CI)M" | Out-Null
    & icacls (Join-Path $R 'logs') /grant "${WebIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'logs\web') /grant "${WebIdentity}:(OI)(CI)M" | Out-Null
    Say "Pool $pool (always running) and site $siteName on http://127.0.0.1:$($config.WebPort) are ready (node via the ASP.NET Core Module)." 'OK'
}

'Proxy' {
    Assert-Admin; Import-IisModule
    $site = Get-Website -Name $config.ProxySite -ErrorAction SilentlyContinue
    if (-not $site) { throw "Site $($config.ProxySite) not found." }
    $ipsFile = Join-Path $R 'config\tester-ips.txt'
    if (-not (Test-Path $ipsFile)) { throw "Create $ipsFile first (-Step Settings)." }
    $entries = New-Object System.Collections.Generic.List[string]
    foreach ($line in Get-Content -LiteralPath $ipsFile) {
        $t = ($line -replace '#.*$', '').Trim()
        if (-not $t) { continue }
        $parts = $t -split '\s+'
        $ip = $null
        if (-not [System.Net.IPAddress]::TryParse($parts[0], [ref]$ip)) { throw "tester-ips.txt: '$($parts[0])' is not an IP address." }
        if ($parts.Count -gt 1) {
            $mask = $null
            if (-not [System.Net.IPAddress]::TryParse($parts[1], [ref]$mask)) { throw "tester-ips.txt: '$($parts[1])' is not a subnet mask." }
            $entries.Add(('        <add ipAddress="{0}" subnetMask="{1}" allowed="true" />' -f $ip, $mask))
        } else { $entries.Add(('        <add ipAddress="{0}" allowed="true" />' -f $ip)) }
    }
    if ($entries.Count -eq 0) { throw 'tester-ips.txt lists no addresses: refusing to publish an open (or a fully closed) site.' }
    $host_ = ([uri]$config.PublicUrl).Host
    $xml = Render 'proxy.web.config' @{ ALLOWED_IPS = ($entries -join "`r`n"); API_PORT = $config.ApiPort; WEB_PORT = $config.WebPort; HOST = $host_; HOST_PATTERN = [regex]::Escape($host_) }
    $tmp = Join-Path $config.Paths.State 'proxy.web.config.candidate'
    Set-Content -LiteralPath $tmp -Value $xml -Encoding UTF8
    $probe = [pscustomobject]@{ ProxyWebConfig = $tmp }
    $guard = Test-MbAccessGuard $probe
    if ($guard.Count -gt 0) { throw "Rendered proxy configuration fails the access guard: $($guard -join '; ')" }

    # Unlock exactly what this site needs, for this site only.
    Set-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $config.ProxySite -Filter 'system.webServer/security/ipSecurity' -Metadata overrideMode -Value Allow
    foreach ($v in 'HTTP_X_FORWARDED_PROTO', 'HTTP_X_FORWARDED_HOST') {
        $have = @(Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $config.ProxySite -Filter "system.webServer/rewrite/allowedServerVariables/add[@name='$v']")
        if ($have.Count -eq 0) { Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $config.ProxySite -Filter 'system.webServer/rewrite/allowedServerVariables' -Name '.' -Value @{ name = $v } }
    }
    $arr = (Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/proxy' -Name enabled).Value
    if (-not $arr) {
        if (-not $EnableArrProxy) { throw 'ARR proxy is disabled server-wide. Re-run with -EnableArrProxy (it only lets sites with proxy rules forward; other sites are unaffected).' }
        Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter 'system.webServer/proxy' -Name enabled -Value $true
        Say 'ARR proxy enabled (server-wide switch; no other setting changed).' 'WARN'
    }
    $target = $config.ProxyWebConfig
    if (Test-Path $target) {
        $backup = Join-Path $R ("backups\proxy\web.config.{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
        Copy-Item -LiteralPath $target -Destination $backup
        Say "Previous web.config saved as $backup."
    }
    Move-Item -LiteralPath $tmp -Destination $target -Force
    Say "Proxy configured: $($entries.Count) tester address(es); /api and /media to :$($config.ApiPort), the rest to :$($config.WebPort); HTTPS only; noindex." 'OK'
}

'WebDeploy' {
    Assert-Admin; Import-IisModule
    if (-not (Test-Path $MsDeploy)) { throw "Web Deploy 3.6 or later is not installed ($MsDeploy)." }
    $wm = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\WebManagement\Server' -ErrorAction SilentlyContinue
    if (-not $wm -or -not ($wm.PSObject.Properties.Name -contains 'EnableRemoteManagement') -or $wm.EnableRemoteManagement -ne 1) {
        throw 'The Web Management Service does not accept remote connections (IIS Manager > server > Management Service).'
    }
    if (-not (Get-LocalUser -Name $DeployAccount -ErrorAction SilentlyContinue)) { throw "Create the local account $DeployAccount first (README)." }
    $user = "$env:COMPUTERNAME\$DeployAccount"

    # IIS Manager Permissions: the deploy account may publish to these two sites, no others.
    [void][Reflection.Assembly]::LoadWithPartialName('Microsoft.Web.Management')
    foreach ($site in $config.ApiSite, $config.WebSite) {
        if (-not (Get-Website -Name $site -ErrorAction SilentlyContinue)) { throw "Site $site not found: run -Step ApiSite and -Step WebSite first." }
        $have = @()
        try { $have = @([Microsoft.Web.Management.Server.ManagementAuthorization]::GetAuthorizedUsers($site, $false, 0, [int]::MaxValue) | Where-Object { $_.Name -ieq $user }) }
        catch { Say "Could not list IIS Manager Permissions on $site ($($_.Exception.Message)); granting." 'WARN' }
        if ($have.Count -eq 0) {
            if ($PSCmdlet.ShouldProcess($site, "IIS Manager Permission for $user")) {
                try { [Microsoft.Web.Management.Server.ManagementAuthorization]::Grant($user, $site, $false) | Out-Null }
                catch { if ($_.Exception.Message -notmatch 'already|exist') { throw } }
            }
            Say "$user may publish to $site." 'OK'
        } else { Say "$user may already publish to $site." }
    }

    # Web Deploy delegation: non-administrators may copy content (contentPath, iisApp) only to
    # sites they hold IIS Manager Permissions for ({userScope}), running as themselves, so the
    # file permissions of the Folders step decide what they can change.
    Add-Type -Path (Join-Path $env:windir 'System32\inetsrv\Microsoft.Web.Administration.dll')
    $sm = New-Object Microsoft.Web.Administration.ServerManager
    $rules = $sm.GetAdministrationConfiguration().GetSection('system.webServer/management/delegation').GetCollection()
    $ok = $false
    foreach ($r in $rules) {
        $providers = @(([string]$r['providers']) -split '\s*,\s*')
        $runAs = $r.GetChildElement('runAs')
        if ($r['enabled'] -and $providers -contains 'contentPath' -and $providers -contains 'iisApp' -and $r['path'] -eq '{userScope}' -and [string]$runAs['identityType'] -eq 'CurrentUser') { $ok = $true }
    }
    if (-not $ok) {
        if ($PSCmdlet.ShouldProcess('Web Deploy delegation', 'Add rule: contentPath, iisApp for {userScope} as the current user')) {
            $rule = $rules.CreateElement('rule')
            $rule['enabled'] = $true
            $rule['providers'] = 'contentPath, iisApp'
            $rule['actions'] = '*'
            $rule['path'] = '{userScope}'
            $rule['pathType'] = 'PathPrefix'
            $rule.GetChildElement('runAs')['identityType'] = 'CurrentUser'
            $perm = $rule.GetCollection('permissions').CreateElement('user')
            $perm['name'] = '*'; $perm['isRole'] = $false; $perm['accessType'] = 'Allow'; $perm['pathType'] = 'PathPrefix'
            $rule.GetCollection('permissions').Add($perm) | Out-Null
            $rules.Add($rule) | Out-Null
            $sm.CommitChanges()
        }
        Say 'Web Deploy delegation rule added (contentPath, iisApp; {userScope}; as the current user).' 'OK'
    } else { Say 'Web Deploy delegation already lets permitted users copy content as themselves.' }
    Say "Publish from Visual Studio with profile MopBoss-Dev as $DeployAccount." 'OK'
}
}
