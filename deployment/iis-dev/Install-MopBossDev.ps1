<#
.SYNOPSIS
  One-time (and repeatable) server setup for the Mop Boss hosted development site. Administrator only.

.DESCRIPTION
  Run each step in order on the VPS from an elevated Windows PowerShell 5.1 window, in the folder
  that holds this script. The default step is Preflight, which changes nothing. Every step only
  touches Mop Boss objects:

    Preflight   Read-only report: IIS features and modules, .NET 10 Hosting Bundle, Node.js,
                GitHub CLI, WinSW, port conflicts, the existing dev.mopboss513 site and its HTTPS
                binding, ARR proxy state, the deploy account, firewall.
    Folders     C:\MopBoss-Dev and its sub-folders with explicit permissions (inheritance off).
    Settings    config\api.settings.json, config\web.runtime.env (generated site secret) and the
                Data Protection certificate config\dataprotection.pfx (generated if missing).
                Existing files are never overwritten.
    ApiSite     Application pool MopBoss-Dev-API (no managed code, always running, environment
                HostedDevelopment, settings file) and site MopBoss-Dev-API on 127.0.0.1:5100.
    Proxy       The dev.mopboss513 site's web.config from templates\proxy.web.config and
                config\tester-ips.txt; unlocks ipSecurity and two rewrite server variables for
                that site only. Previous web.config is backed up to backups\proxy.
    WebService  Windows service MopBoss-Dev-Web (WinSW, virtual account NT SERVICE\MopBoss-Dev-Web)
                and the deploy account's start/stop/query right on it (and nothing else).
    Agent       Copies the deployment scripts to deploy\ (read-only for the deploy account) and
                registers the scheduled task \MopBoss\MopBoss-Dev-Deploy-Agent as the deploy account.
    Token       Stores the agent's GitHub token encrypted (DPAPI, machine scope) and checks it.

.EXAMPLE
  .\Install-MopBossDev.ps1                       # preflight only
  .\Install-MopBossDev.ps1 -Step Folders
  .\Install-MopBossDev.ps1 -Step Proxy           # also after editing config\tester-ips.txt
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('Preflight', 'Folders', 'Settings', 'ApiSite', 'Proxy', 'WebService', 'Agent', 'Token')]
    [string]$Step = 'Preflight',
    [string]$Root,
    [string]$DeployAccount = 'mopboss-deploy',
    [string]$WinSWPath,
    [switch]$EnableArrProxy
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'MopBossDev.psm1') -Force
$config = Get-MbConfig -Root $Root
$R = $config.Root
$WinSWSha256 = '77bc980a0ad882ada588d7682ad4281fcdf4a540e6dd599e35d3a28d1f622448'   # WinSW v2.14.2 WinSW-x64.exe (GitHub release digest)
$PoolIdentity = "IIS AppPool\$($config.ApiPool)"
$ServiceIdentity = "NT SERVICE\$($config.WebService)"
$Admins = '*S-1-5-32-544'
$System = '*S-1-5-18'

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
            Check ($https.Count -gt 0) 'It has an HTTPS binding.' 'It has no HTTPS binding yet (see README: HTTPS certificate).'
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
            $owners = @(Get-WebBinding | Where-Object { $_.bindingInformation -match ":$($port):" } | ForEach-Object { $_.ItemXPath -replace ".*name='([^']+)'.*", '$1' } | Where-Object { $_ -ne $config.ApiSite })
            Check ($owners.Count -eq 0) "No other IIS site binds port $port." "Port $port is bound by IIS site(s): $($owners -join ', ')."
        }
    }
    $dotnet = @(& $config.DotNet --list-runtimes 2>$null | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 10\.' })
    Check ($dotnet.Count -gt 0) "ASP.NET Core 10 runtime: $($dotnet[-1])" 'ASP.NET Core 10 runtime missing (.NET 10 Hosting Bundle).'
    $nodeVersion = if (Test-Path $config.Node) { (& $config.Node --version) } else { '' }
    Check ($nodeVersion -match '^v(2[2-9]|[3-9]\d)\.') "Node.js $nodeVersion" "Node.js 22 LTS or later not found at $($config.Node)."
    Check (Test-Path $config.GitHubCli) 'GitHub CLI installed (verifies build provenance).' "GitHub CLI not found at $($config.GitHubCli)."
    foreach ($port in $config.ApiPort, $config.WebPort) {
        $l = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
        $mine = $false
        if ($l.Count -gt 0) {
            $p = Get-Process -Id $l[0].OwningProcess -ErrorAction SilentlyContinue
            $mine = $p -and ($p.ProcessName -in 'node', 'MopBoss-Dev-Web', 'System', 'w3wp')
        }
        Check ($l.Count -eq 0 -or $mine) "Port $port is free (or ours)." "Port $port is already used by process $($l[0].OwningProcess)."
        $open = @(Get-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -ErrorAction SilentlyContinue | Where-Object { ($_ | Get-NetFirewallPortFilter).LocalPort -contains [string]$port })
        Check ($open.Count -eq 0) "No inbound firewall rule opens port $port." "Firewall rule '$($open[0].DisplayName)' opens internal port $port."
    }
    $acct = Get-LocalUser -Name $DeployAccount -ErrorAction SilentlyContinue
    Check ([bool]$acct) "Deploy account $DeployAccount exists." "Local account $DeployAccount does not exist (see README: Deployment identity)."
    if ($acct) {
        $isAdmin = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*\$DeployAccount" }).Count -gt 0
        Check (-not $isAdmin) 'Deploy account is not an administrator.' 'Deploy account is a member of Administrators: remove it.'
    }
    $winsw = Join-Path $R 'service\MopBoss-Dev-Web.exe'
    if ($WinSWPath) { $winsw = $WinSWPath }
    if (Test-Path $winsw) { Check ((Get-MbSha256 $winsw) -eq $WinSWSha256) 'WinSW v2.14.2 x64 verified.' "WinSW at $winsw does not match the v2.14.2 SHA-256." }
    else { Say "WinSW not found yet ($winsw); needed for -Step WebService." 'WARN' }
    if ($issues -gt 0) { Say "$issues problem(s) to fix before installing." 'FAIL'; exit 1 }
    Say 'Preflight passed.' 'OK'
}

'Folders' {
    Assert-Admin
    if (-not (Get-LocalUser -Name $DeployAccount -ErrorAction SilentlyContinue)) { throw "Create the local account $DeployAccount first (README)." }
    $D = "$env:COMPUTERNAME\$DeployAccount"
    foreach ($sub in 'api', 'web', 'releases', 'incoming', 'state', 'state\agent', 'logs\deploy', 'logs\web', 'config', 'service', 'deploy', 'data\media', 'data\web', 'backups\proxy') {
        New-Item -ItemType Directory -Force -Path (Join-Path $R $sub) | Out-Null
    }
    Set-Acl2 $R @("${D}:(RX)") -Reset                                     # deploy: traverse and read the root only
    foreach ($m in 'api', 'web', 'releases', 'incoming', 'state', 'logs\deploy') { Set-Acl2 (Join-Path $R $m) @("${D}:(OI)(CI)M") }
    Set-Acl2 (Join-Path $R 'deploy') @("${D}:(OI)(CI)RX")                 # scripts: read and run, never change
    & icacls (Join-Path $R 'config') /remove:g $D | Out-Null              # config: per-file grants only (Settings step)
    & icacls (Join-Path $R 'service') /remove:g $D | Out-Null
    & icacls (Join-Path $R 'data') /remove:g $D | Out-Null
    & icacls (Join-Path $R 'logs\web') /remove:g $D | Out-Null
    & icacls (Join-Path $R 'backups') /remove:g $D | Out-Null
    Say "Folders under $R created; inherited permissions removed; deploy account limited to api, web, releases, incoming, state, logs\deploy." 'OK'
}

'Settings' {
    Assert-Admin
    $D = "$env:COMPUTERNAME\$DeployAccount"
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
    # Permissions: runtime identities read their own settings; the deploy account reads the API's
    # (it runs the new build's schema check with them); nobody else.
    foreach ($f in $settings, $pfx, $runtime, $ips) { if (Test-Path $f) { & icacls $f /inheritance:r /grant:r "${Admins}:F" "${System}:F" | Out-Null } }
    & icacls $settings /grant "${D}:R" | Out-Null
    & icacls $pfx /grant "${D}:R" | Out-Null
    if ((Get-Command Get-WebAppPoolState -ErrorAction SilentlyContinue) -and (Test-Path "IIS:\AppPools\$($config.ApiPool)")) {
        & icacls $settings /grant "${PoolIdentity}:R" | Out-Null; & icacls $pfx /grant "${PoolIdentity}:R" | Out-Null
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
    if (-not (Test-Path "IIS:\AppPools\$pool")) {
        if ($PSCmdlet.ShouldProcess($pool, 'Create application pool')) { New-WebAppPool -Name $pool | Out-Null }
    }
    $pp = "IIS:\AppPools\$pool"
    Set-ItemProperty $pp -Name managedRuntimeVersion -Value ''
    Set-ItemProperty $pp -Name startMode -Value 'AlwaysRunning'
    Set-ItemProperty $pp -Name processModel.identityType -Value 'ApplicationPoolIdentity'
    Set-ItemProperty $pp -Name processModel.loadUserProfile -Value $true
    Set-ItemProperty $pp -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
    Set-ItemProperty $pp -Name recycling.periodicRestart.time -Value ([TimeSpan]::Zero)
    $filter = "system.applicationHost/applicationPools/add[@name='$pool']/environmentVariables"
    foreach ($kv in @(@('ASPNETCORE_ENVIRONMENT', $config.AspNetEnvironment), @('MOPBOSS_SETTINGS_FILE', $config.Paths.ApiSettings))) {
        Remove-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -AtElement @{ name = $kv[0] } -ErrorAction SilentlyContinue
        Add-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name '.' -Value @{ name = $kv[0]; value = $kv[1] }
    }
    $existing = Get-Website -Name $siteName -ErrorAction SilentlyContinue
    if (-not $existing) {
        if ($PSCmdlet.ShouldProcess($siteName, "Create site on 127.0.0.1:$($config.ApiPort)")) {
            New-Website -Name $siteName -PhysicalPath $config.Paths.Api -ApplicationPool $pool -IPAddress '127.0.0.1' -Port $config.ApiPort -HostHeader '' | Out-Null
        }
    } else {
        $b = @(Get-WebBinding -Name $siteName)
        if ($b.Count -ne 1 -or $b[0].bindingInformation -ne "127.0.0.1:$($config.ApiPort):" -or $existing.physicalPath -ne $config.Paths.Api) {
            throw "Site $siteName exists with unexpected bindings or folder; fix it by hand (expected http 127.0.0.1:$($config.ApiPort), $($config.Paths.Api))."
        }
    }
    if ((Get-WebGlobalModule | ForEach-Object Name) -contains 'ApplicationInitializationModule') {
        Set-ItemProperty "IIS:\Sites\$siteName" -Name applicationDefaults.preloadEnabled -Value $true
    }
    if (-not (Test-Path (Join-Path $config.Paths.Api 'MopBoss.Server.dll'))) {
        Copy-Item (Join-Path $PSScriptRoot 'templates\app_offline.htm') (Join-Path $config.Paths.Api 'app_offline.htm') -Force
    }
    & icacls $config.Paths.Api /grant "${PoolIdentity}:(OI)(CI)RX" | Out-Null
    & icacls (Join-Path $R 'data\media') /grant "${PoolIdentity}:(OI)(CI)M" | Out-Null
    & icacls $R /grant "${PoolIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'config') /grant "${PoolIdentity}:(RX)" | Out-Null
    foreach ($f in $config.Paths.ApiSettings, (Join-Path $R 'config\dataprotection.pfx')) { if (Test-Path $f) { & icacls $f /grant "${PoolIdentity}:R" | Out-Null } }
    Say "Pool $pool (HostedDevelopment, settings file, always running) and site $siteName on http://127.0.0.1:$($config.ApiPort) are ready." 'OK'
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
    & icacls $target /grant "$env:COMPUTERNAME\$($DeployAccount):R" | Out-Null   # the agent checks the guard before deploying
    Say "Proxy configured: $($entries.Count) tester address(es); /api and /media to :$($config.ApiPort), the rest to :$($config.WebPort); HTTPS only; noindex." 'OK'
}

'WebService' {
    Assert-Admin
    $svcDir = Join-Path $R 'service'
    $exe = Join-Path $svcDir 'MopBoss-Dev-Web.exe'
    if ($WinSWPath) { Copy-Item -LiteralPath $WinSWPath -Destination $exe -Force }
    if (-not (Test-Path $exe)) { throw 'Give -WinSWPath (WinSW-x64.exe v2.14.2).' }
    if ((Get-MbSha256 $exe) -ne $WinSWSha256) { Remove-Item $exe -Force; throw 'WinSW does not match the v2.14.2 x64 SHA-256; removed.' }
    if (-not (Test-Path $config.Node)) { throw "Node.js not found at $($config.Node)." }
    $vars = Read-MbRuntimeEnv $config.Paths.WebRuntime
    $esc = { param($s) [System.Security.SecurityElement]::Escape([string]$s) }
    $envXml = ($vars.Keys | ForEach-Object { '  <env name="{0}" value="{1}" />' -f (& $esc $_), (& $esc $vars[$_]) }) -join "`r`n"
    $xml = Render 'MopBoss-Dev-Web.template.xml' @{ ROOT = $R; NODE = $config.Node; WEB_PORT = $config.WebPort; ENV = $envXml }
    $xmlPath = Join-Path $svcDir 'MopBoss-Dev-Web.xml'
    Set-Content -LiteralPath $xmlPath -Value $xml -Encoding UTF8
    & icacls $svcDir /inheritance:r /grant:r "${Admins}:(OI)(CI)F" "${System}:(OI)(CI)F" | Out-Null
    $svc = Get-Service -Name $config.WebService -ErrorAction SilentlyContinue
    if (-not $svc) {
        & $exe install | Out-Null
        if ($LASTEXITCODE) { throw 'WinSW install failed.' }
        & sc.exe config $config.WebService obj= $ServiceIdentity start= delayed-auto | Out-Null
        if ($LASTEXITCODE) { throw 'Could not set the service account.' }
        Say "Service $($config.WebService) installed, running as $ServiceIdentity."
    } else { Say "Service $($config.WebService) exists; definition refreshed." }
    & icacls $svcDir /grant "${ServiceIdentity}:(OI)(CI)RX" | Out-Null
    & icacls $config.Paths.Web /grant "${ServiceIdentity}:(OI)(CI)RX" | Out-Null
    & icacls (Join-Path $R 'data\web') /grant "${ServiceIdentity}:(OI)(CI)M" | Out-Null
    & icacls (Join-Path $R 'logs\web') /grant "${ServiceIdentity}:(OI)(CI)M" | Out-Null
    & icacls $R /grant "${ServiceIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'data') /grant "${ServiceIdentity}:(RX)" | Out-Null
    & icacls (Join-Path $R 'logs') /grant "${ServiceIdentity}:(RX)" | Out-Null
    # Delegate start/stop/query of THIS service to the deploy account (CC LC LO RP WP RC); nothing else.
    $sid = (New-Object Security.Principal.NTAccount("$env:COMPUTERNAME\$DeployAccount")).Translate([Security.Principal.SecurityIdentifier]).Value
    $sddl = ((& sc.exe sdshow $config.WebService) -join '').Trim()
    if ($sddl -notmatch [regex]::Escape($sid)) {
        $ace = "(A;;CCLCLORPWPRC;;;$sid)"
        $new = if ($sddl -match 'S:') { $sddl -replace 'S:', "${ace}S:" } else { $sddl + $ace }
        & sc.exe sdset $config.WebService $new | Out-Null
        if ($LASTEXITCODE) { throw 'Could not delegate service control to the deploy account.' }
    }
    if ((Get-Service $config.WebService).Status -eq 'Running') { Restart-Service $config.WebService }
    Say "Service ready; the deploy account may start, stop and query only this service." 'OK'
}

'Agent' {
    Assert-Admin
    $dest = Join-Path $R 'deploy'
    foreach ($f in 'MopBossDev.psm1', 'Update-MopBossDev.ps1', 'Restore-MopBossDev.ps1', 'Test-MopBossDev.ps1', 'Install-MopBossDev.ps1', 'README.md') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $f) -Destination $dest -Force
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $dest 'templates') | Out-Null
    Copy-Item -Path (Join-Path $PSScriptRoot 'templates\*') -Destination (Join-Path $dest 'templates') -Force
    Get-ChildItem $dest -Recurse -File | Unblock-File
    $xml = Render 'MopBoss-Dev-Deploy-Agent.task.xml' @{ ROOT = $R; DEPLOY_ACCOUNT = "$env:COMPUTERNAME\$DeployAccount" }
    $cred = Get-Credential -UserName "$env:COMPUTERNAME\$DeployAccount" -Message 'Password of the deploy account (stored by Task Scheduler, not by these scripts)'
    $plain = $cred.GetNetworkCredential().Password
    try {
        Register-ScheduledTask -TaskName 'MopBoss-Dev-Deploy-Agent' -TaskPath '\MopBoss\' -Xml $xml -User $cred.UserName -Password $plain -Force | Out-Null
    } finally { $plain = $null }
    Say "Scripts copied to $dest (read-only for the deploy account); task \MopBoss\MopBoss-Dev-Deploy-Agent registered (every 2 minutes, least privilege)." 'OK'
}

'Token' {
    Assert-Admin
    $t = Read-Host -AsSecureString 'Fine-grained GitHub token for the deploy agent (input hidden)'
    Set-MbGitHubToken $config $t
    $D = "$env:COMPUTERNAME\$DeployAccount"
    & icacls $config.Paths.Token /inheritance:r /grant:r "${Admins}:F" "${System}:F" "${D}:R" | Out-Null
    $token = Get-MbGitHubToken $config
    try {
        $repo = Invoke-RestMethod -Uri "https://api.github.com/repos/$($config.Repository)" -Headers @{ Authorization = "Bearer $token"; 'X-GitHub-Api-Version' = '2022-11-28' } -UseBasicParsing -UserAgent 'mopboss-dev-deploy-agent'
        Invoke-MbGitHub $config $token "deployments?environment=$($config.Environment)&per_page=1" | Out-Null
        Invoke-MbGitHub $config $token 'actions/artifacts?per_page=1' | Out-Null
        Say "Token stored and works for $($repo.full_name) (deployments and Actions artifacts readable)." 'OK'
    } catch { Say "Token stored, but a check failed: $($_.Exception.Message -replace '(?i)bearer\s+\S+', 'Bearer [redacted]')" 'FAIL'; exit 1 }
}
}
