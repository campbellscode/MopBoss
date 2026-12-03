# Shared settings and helpers for the Mop Boss hosted development site (dev.mopboss513.com),
# used by Install-MopBossDev.ps1 and Test-MopBossDev.ps1 on the server.
# Windows PowerShell 5.1 compatible (the VPS's built-in shell); ASCII only.
#
# Deployments are done from Visual Studio (publish profile MopBoss-Dev, Web Deploy); nothing here
# deploys. Nothing here prints a secret.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------- configuration

$script:Defaults = [ordered]@{
    Root              = 'C:\MopBoss-Dev'
    ApiSite           = 'MopBoss-Dev-API'      # IIS site and application pool (ASP.NET Core, in-process)
    ApiPool           = 'MopBoss-Dev-API'
    ApiPort           = 5100
    WebSite           = 'MopBoss-Dev-Web'      # IIS site and application pool (node, out-of-process)
    WebPool           = 'MopBoss-Dev-Web'
    WebPort           = 3100
    ProxySite         = 'dev.mopboss513'
    ProxyWebConfig    = 'C:\inetpub\sites\dev.mopboss513\web.config'
    PublicUrl         = 'https://dev.mopboss513.com'
    AspNetEnvironment = 'HostedDevelopment'
    DotNet            = 'C:\Program Files\dotnet\dotnet.exe'
    Node              = 'C:\Program Files\nodejs\node.exe'   # must match ServerNode in Build-MopBossDevWeb.ps1
}

function Get-MbConfig {
    <# Defaults, overridden by <Root>\config\deploy.psd1 when it exists (administrator-managed, no secrets). #>
    param([string]$Root)
    $c = [ordered]@{}
    foreach ($k in $script:Defaults.Keys) { $c[$k] = $script:Defaults[$k] }
    if ($Root) { $c.Root = $Root }
    $override = Join-Path $c.Root 'config\deploy.psd1'
    if (Test-Path -LiteralPath $override) {
        $o = Import-PowerShellDataFile -LiteralPath $override
        foreach ($k in $o.Keys) {
            if ($k -eq 'Root') { continue }
            if (-not $c.Contains($k)) { throw "deploy.psd1: unknown setting '$k'." }
            $c[$k] = $o[$k]
        }
    }
    $c.Paths = [pscustomobject][ordered]@{
        Api         = Join-Path $c.Root 'api'
        Web         = Join-Path $c.Root 'web'
        State       = Join-Path $c.Root 'state'
        ApiSettings = Join-Path $c.Root 'config\api.settings.json'
        WebRuntime  = Join-Path $c.Root 'config\web.runtime.env'
    }
    return [pscustomobject]$c
}

# ---------------------------------------------------------------- helpers

$script:LogFile = $null   # set by a caller that wants a copy of the output

function Write-MbLog {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Message, [ValidateSet('INFO', 'WARN', 'FAIL', 'OK')][string]$Level = 'INFO')
    $line = '{0} {1,-4} {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Level, $Message
    switch ($Level) {
        'WARN' { Write-Host $line -ForegroundColor Yellow }
        'FAIL' { Write-Host $line -ForegroundColor Red }
        'OK'   { Write-Host $line -ForegroundColor Green }
        default { Write-Host $line }
    }
    if ($script:LogFile) { Add-Content -LiteralPath $script:LogFile -Value $line -Encoding UTF8 }
}

function Invoke-MbHttp {
    param(
        [Parameter(Mandatory)][string]$Url,
        [string]$Method = 'GET',
        [hashtable]$Headers = @{},
        [string]$Body,
        [int]$TimeoutSec = 20
    )
    $req = [System.Net.HttpWebRequest]::Create($Url)
    $req.Method = $Method
    $req.AllowAutoRedirect = $false
    $req.Timeout = $TimeoutSec * 1000
    $req.ReadWriteTimeout = $TimeoutSec * 1000
    $req.UserAgent = 'mopboss-dev-check'
    foreach ($k in $Headers.Keys) {
        switch ($k) {
            'Accept' { $req.Accept = $Headers[$k] }
            'Content-Type' { $req.ContentType = $Headers[$k] }
            default { $req.Headers[$k] = $Headers[$k] }
        }
    }
    try {
        if ($PSBoundParameters.ContainsKey('Body')) {
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($Body)
            $req.ContentLength = $bytes.Length
            $s = $req.GetRequestStream(); $s.Write($bytes, 0, $bytes.Length); $s.Dispose()
        }
        $res = $req.GetResponse()
    } catch [System.Net.WebException] {
        if ($_.Exception.Response) { $res = $_.Exception.Response }
        else { return [pscustomobject]@{ Status = 0; Headers = @{}; Body = ''; Error = $_.Exception.Message } }
    }
    try {
        $reader = New-Object System.IO.StreamReader($res.GetResponseStream())
        $text = $reader.ReadToEnd(); $reader.Dispose()
        $h = @{}; foreach ($k in $res.Headers.AllKeys) { $h[$k] = $res.Headers[$k] }
        return [pscustomobject]@{ Status = [int]$res.StatusCode; Headers = $h; Body = $text; Error = $null }
    } finally { $res.Dispose() }
}

function Wait-MbHttp {
    <# Polls until the URL answers with one of the expected status codes, or the timeout passes. #>
    param([Parameter(Mandatory)][string]$Url, [int[]]$Expect = @(200), [int]$TimeoutSec = 90, [hashtable]$Headers = @{})
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        $r = Invoke-MbHttp -Url $Url -Headers $Headers -TimeoutSec ([Math]::Max(1, [Math]::Min(15, $TimeoutSec)))
        if ($Expect -contains $r.Status) { return $r }
        if ((Get-Date).AddSeconds(2) -ge $deadline) { break }
        Start-Sleep -Seconds 2
    } while ((Get-Date) -lt $deadline)
    return $r
}

function Test-MbAccessGuard {
    <#
      The public reverse proxy must restrict access to listed tester addresses and send noindex.
      Returns a list of problems (empty = guarded). Deployments refuse to run while it is not.
    #>
    param([Parameter(Mandatory)]$Config)
    $p = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $Config.ProxyWebConfig)) { $p.Add("Proxy web.config not found at $($Config.ProxyWebConfig)."); return ,$p }
    try { [xml]$x = Get-Content -LiteralPath $Config.ProxyWebConfig -Raw } catch { $p.Add('Proxy web.config is not valid XML.'); return ,$p }
    $ws = $x.SelectSingleNode('/configuration/system.webServer')
    $ip = $x.SelectSingleNode('/configuration/system.webServer/security/ipSecurity')
    if (-not $ws -or -not $ip) { $p.Add('No IP allowlist (system.webServer/security/ipSecurity) in the proxy web.config.') }
    else {
        if ($ip.GetAttribute('allowUnlisted') -ne 'false') { $p.Add('The IP allowlist must set allowUnlisted="false".') }
        $allowed = @($ip.SelectNodes('add') | Where-Object { $_.GetAttribute('allowed') -ne 'false' -and $_.GetAttribute('ipAddress') })
        if ($allowed.Count -eq 0) { $p.Add('The IP allowlist lists no tester addresses.') }
        foreach ($a in $allowed) {
            $addr = $a.GetAttribute('ipAddress'); $mask = $a.GetAttribute('subnetMask')
            if ($addr -in '0.0.0.0', '::') { $p.Add('The IP allowlist may not allow every address.') }
            if ($mask -and $mask -in '0.0.0.0', '0') { $p.Add('The IP allowlist may not use an all-addresses subnet.') }
        }
    }
    $robots = $x.SelectSingleNode("/configuration/system.webServer/httpProtocol/customHeaders/add[@name='X-Robots-Tag']")
    if (-not $robots -or $robots.GetAttribute('value') -notmatch 'noindex') { $p.Add('The proxy does not send X-Robots-Tag: noindex.') }
    return ,$p
}

function Read-MbRuntimeEnv {
    <# KEY=VALUE lines from config\web.runtime.env (comments with #). Values are never logged. #>
    param([Parameter(Mandatory)][string]$Path)
    $vars = [ordered]@{}
    foreach ($line in [System.IO.File]::ReadAllLines($Path)) {
        $t = $line.Trim()
        if (-not $t -or $t.StartsWith('#')) { continue }
        $i = $t.IndexOf('=')
        if ($i -lt 1) { throw "web.runtime.env: line without KEY=VALUE." }
        $vars[$t.Substring(0, $i).Trim()] = $t.Substring($i + 1).Trim()
    }
    return $vars
}

Export-ModuleMember -Function *-Mb*
