# Shared functions for the Mop Boss hosted development deployment (dev.mopboss513.com).
# Windows PowerShell 5.1 compatible (the VPS's built-in shell); ASCII only.
#
# Nothing here prints a secret: the GitHub token, connection strings, the shared site secret
# and certificate passwords are read only where needed and never written to a log.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------- configuration

$script:Defaults = [ordered]@{
    Root                 = 'C:\MopBoss-Dev'
    Repository           = 'campbellscode/MopBoss'
    Workflow             = '.github/workflows/deploy-dev.yml'
    WorkflowBranch       = 'main'
    Environment          = 'development'
    DeploymentTask       = 'deploy:iis-dev'
    MaxDeploymentAgeMinutes = 120
    ApiSite              = 'MopBoss-Dev-API'
    ApiPool              = 'MopBoss-Dev-API'
    ApiPort              = 5100
    WebService           = 'MopBoss-Dev-Web'
    WebPort              = 3100
    ProxySite            = 'dev.mopboss513'
    ProxyWebConfig       = 'C:\inetpub\sites\dev.mopboss513\web.config'
    PublicUrl            = 'https://dev.mopboss513.com'
    AspNetEnvironment    = 'HostedDevelopment'
    KeepReleases         = 5
    DotNet               = 'C:\Program Files\dotnet\dotnet.exe'
    Node                 = 'C:\Program Files\nodejs\node.exe'
    GitHubCli            = 'C:\Program Files\GitHub CLI\gh.exe'
    # IIS on the VPS. 'Process' runs the API and website as plain processes; it exists only for
    # the isolated test harness and is never written by Install-MopBossDev.ps1.
    HostMode             = 'IIS'
    # Time limits (seconds). Every wait in a deployment is bounded; the scheduled task adds an
    # overall limit (ExecutionTimeLimit) on top.
    HealthTimeoutSeconds      = 180   # after a switch: content refresh + all health checks share this budget
    SchemaCheckTimeoutSeconds = 180   # dotnet MopBoss.Server.dll check-schema
    AttestationTimeoutSeconds = 180   # gh attestation verify
    StopTimeoutSeconds        = 60    # stopping or starting the website service
    GitHubTimeoutSeconds      = 60    # each GitHub API call
    DownloadTimeoutSeconds    = 600   # artifact download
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
    if ($c.HostMode -notin 'IIS', 'Process') { throw 'deploy.psd1: HostMode must be IIS or Process.' }
    $c.Paths = [pscustomobject][ordered]@{
        Api          = Join-Path $c.Root 'api'
        Web          = Join-Path $c.Root 'web'
        Releases     = Join-Path $c.Root 'releases'
        Incoming     = Join-Path $c.Root 'incoming'
        State        = Join-Path $c.Root 'state'
        Agent        = Join-Path $c.Root 'state\agent'
        DeployLogs   = Join-Path $c.Root 'logs\deploy'
        ProcessLogs  = Join-Path $c.Root 'logs\process'
        ApiSettings  = Join-Path $c.Root 'config\api.settings.json'
        WebRuntime   = Join-Path $c.Root 'config\web.runtime.env'
        Token        = Join-Path $c.Root 'state\agent\github-token.bin'
        Processed    = Join-Path $c.Root 'state\agent\processed-deployments.txt'
        Lock         = Join-Path $c.Root 'state\deploy.lock'
        InProgress   = Join-Path $c.Root 'state\in-progress.json'
        Current      = Join-Path $c.Root 'state\current.json'
        History      = Join-Path $c.Root 'state\history.jsonl'
    }
    return [pscustomobject]$c
}

# ---------------------------------------------------------------- logging

$script:LogFile = $null

function Start-MbLog {
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$Name)
    New-Item -ItemType Directory -Force -Path $Config.Paths.DeployLogs | Out-Null
    $safe = ($Name -replace '[^A-Za-z0-9._-]', '_')
    $script:LogFile = Join-Path $Config.Paths.DeployLogs ('{0}-{1}.log' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $safe)
    Write-MbLog "Log: $script:LogFile"
}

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

# ---------------------------------------------------------------- lock (one deployment or restore at a time)

function Enter-MbLock {
    <# An exclusive handle on state\deploy.lock. Windows releases it if the process dies, so a crash never leaves a stale lock. #>
    param([Parameter(Mandatory)]$Config)
    New-Item -ItemType Directory -Force -Path $Config.Paths.State | Out-Null
    try {
        return [System.IO.File]::Open($Config.Paths.Lock, 'OpenOrCreate', 'ReadWrite', 'None')
    } catch {
        throw 'Another deployment or restore is running on this server (state\deploy.lock is held). Nothing was changed.'
    }
}

function Exit-MbLock { param($Handle) if ($Handle) { $Handle.Dispose() } }

# ---------------------------------------------------------------- HTTP (status codes without exceptions, no auto-redirect)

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
    $req.UserAgent = 'mopboss-dev-deploy'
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

# ---------------------------------------------------------------- releases and bundles

function Get-MbSha256 { param([string]$Path) (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Read-MbManifest {
    param([Parameter(Mandatory)][string]$ReleaseDir)
    $file = Join-Path $ReleaseDir 'manifest.json'
    if (-not (Test-Path -LiteralPath $file)) { throw "No manifest.json in $ReleaseDir." }
    $m = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($m.schema -ne 1) { throw 'Unsupported manifest schema.' }
    if ($m.commit -notmatch '^[0-9a-f]{40}$') { throw 'Manifest commit is not a full SHA.' }
    if ($m.release -notmatch '^[A-Za-z0-9._-]{1,80}$') { throw 'Manifest release id is not valid.' }
    if ($m.mode -notin 'forward', 'rollback') { throw 'Manifest mode must be forward or rollback.' }
    if ([int64]$m.sequence -lt 1) { throw 'Manifest sequence is missing.' }
    return $m
}

function Test-MbReleaseFiles {
    <# Every file listed in checksums.sha256 is present and unchanged, and nothing else was added. #>
    param([Parameter(Mandatory)][string]$ReleaseDir)
    $sums = Join-Path $ReleaseDir 'checksums.sha256'
    if (-not (Test-Path -LiteralPath $sums)) { throw "No checksums.sha256 in $ReleaseDir." }
    $expected = @{}
    foreach ($line in [System.IO.File]::ReadAllLines($sums)) {
        if ($line -match '^([0-9a-f]{64})  (.+)$') { $expected[$Matches[2]] = $Matches[1] }
    }
    if ($expected.Count -eq 0) { throw 'checksums.sha256 lists no files.' }
    $base = (Resolve-Path -LiteralPath $ReleaseDir).Path.TrimEnd('\') + '\'
    $problems = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    $files = @(Get-ChildItem -LiteralPath (Join-Path $ReleaseDir 'api'), (Join-Path $ReleaseDir 'web') -Recurse -File -Force)
    $files += Get-Item -LiteralPath (Join-Path $ReleaseDir 'manifest.json')
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($base.Length).Replace('\', '/')
        $seen[$rel] = $true
        if (-not $expected.ContainsKey($rel)) { $problems.Add("unexpected file: $rel"); continue }
        if ((Get-MbSha256 $f.FullName) -ne $expected[$rel]) { $problems.Add("changed file: $rel") }
    }
    foreach ($k in $expected.Keys) { if (-not $seen.ContainsKey($k)) { $problems.Add("missing file: $k") } }
    if ($problems.Count -gt 0) {
        throw ('Release files do not match their checksums ({0} problem(s)), first: {1}' -f $problems.Count, $problems[0])
    }
}

function Expand-MbBundle {
    <# Unpacks a bundle into releases\<release> after checking every file, and returns that folder. #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$BundlePath)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    New-Item -ItemType Directory -Force -Path $Config.Paths.Incoming, $Config.Paths.Releases | Out-Null
    $tmp = Join-Path $Config.Paths.Incoming ('unpack-' + [guid]::NewGuid().ToString('N'))
    [System.IO.Compression.ZipFile]::ExtractToDirectory($BundlePath, $tmp)
    try {
        $m = Read-MbManifest $tmp
        Test-MbReleaseFiles $tmp
        $dest = Join-Path $Config.Paths.Releases $m.release
        if (Test-Path -LiteralPath $dest) {
            $existing = Read-MbManifest $dest
            if ($existing.commit -ne $m.commit) { throw "Release $($m.release) already exists for a different commit." }
            Test-MbReleaseFiles $dest
            Write-MbLog "Release $($m.release) is already unpacked and intact; reusing it."
        } else {
            Move-Item -LiteralPath $tmp -Destination $dest
            $tmp = $null
        }
        return $dest
    } finally {
        if ($tmp -and (Test-Path -LiteralPath $tmp)) { Remove-Item -LiteralPath $tmp -Recurse -Force }
    }
}

# ---------------------------------------------------------------- state (what is live, what was live)

function Get-MbState {
    param([Parameter(Mandatory)]$Config)
    if (Test-Path -LiteralPath $Config.Paths.Current) {
        return Get-Content -LiteralPath $Config.Paths.Current -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    return $null
}

function Save-MbState {
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)]$Manifest, [Parameter(Mandatory)][string]$Outcome,
          [string]$Previous, [string]$Source = 'manual', [string]$Note)
    $entry = [ordered]@{
        release       = $Manifest.release
        commit        = $Manifest.commit
        sequence      = [int64]$Manifest.sequence
        workflowRunId = [int64]$Manifest.workflowRunId
        mode          = $Manifest.mode
        outcome       = $Outcome
        previous      = $Previous
        source        = $Source
        note          = $Note
        at            = (Get-Date).ToUniversalTime().ToString('o')
        by            = [Environment]::UserName
    }
    New-Item -ItemType Directory -Force -Path $Config.Paths.State | Out-Null
    Add-Content -LiteralPath $Config.Paths.History -Value ($entry | ConvertTo-Json -Compress) -Encoding UTF8
    if ($Outcome -in 'deployed', 'restored') {
        ($entry | ConvertTo-Json) | Set-Content -LiteralPath $Config.Paths.Current -Encoding UTF8
    }
}

function Test-MbDeploymentOrder {
    <#
      Refuses downgrades and replays unless the operation is an explicitly authorised rollback.
      Forward releases must come later on the branch (higher sequence) and, when both were built
      by the workflow, from a later workflow run. Redeploying the live commit is allowed (repair).
      Returns $null when allowed, otherwise the reason.
    #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)]$Manifest, [switch]$Rollback)
    $state = Get-MbState $Config
    if (-not $state) { return $null }
    if ($Manifest.commit -eq $state.commit) { return $null }
    if ($Rollback -or $Manifest.mode -eq 'rollback') { return $null }
    if ([int64]$Manifest.sequence -le [int64]$state.sequence) {
        return "commit $($Manifest.commit) (sequence $($Manifest.sequence)) is not newer than the live commit $($state.commit) (sequence $($state.sequence)); deploy it as an explicit rollback"
    }
    if ([int64]$Manifest.workflowRunId -gt 0 -and [int64]$state.workflowRunId -gt 0 -and [int64]$Manifest.workflowRunId -le [int64]$state.workflowRunId) {
        return "workflow run $($Manifest.workflowRunId) is older than the run that built the live release ($($state.workflowRunId)); an obsolete deployment cannot be replayed"
    }
    return $null
}

function Remove-MbOldReleases {
    param([Parameter(Mandatory)]$Config)
    $state = Get-MbState $Config
    $keep = @()
    if ($state) { $keep += $state.release; if ($state.previous) { $keep += $state.previous } }
    $dirs = @(Get-ChildItem -LiteralPath $Config.Paths.Releases -Directory | Sort-Object LastWriteTime -Descending)
    $i = 0
    foreach ($d in $dirs) {
        $i++
        if ($i -le $Config.KeepReleases -or $keep -contains $d.Name) { continue }
        Write-MbLog "Removing old release $($d.Name)."
        Remove-Item -LiteralPath $d.FullName -Recurse -Force
    }
}

# ---------------------------------------------------------------- access guard (fail closed)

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

# ---------------------------------------------------------------- database compatibility (never changes the database)

function Invoke-MbNative {
    <#
      Runs a program with extra environment variables (never logged), captures stdout and stderr,
      and kills its whole process tree if it has not finished within TimeoutSec.
      Returns Code (-1 on timeout), TimedOut and Output (non-empty lines).
    #>
    param([Parameter(Mandatory)][string]$FilePath, [string[]]$Arguments = @(), [string]$WorkingDirectory,
          [hashtable]$Environment = @{}, [Parameter(Mandatory)][int]$TimeoutSec)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = ($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    if ($WorkingDirectory) { $psi.WorkingDirectory = $WorkingDirectory }
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Environment.Keys) {
        if ($null -eq $Environment[$k]) { $psi.EnvironmentVariables.Remove($k) } else { $psi.EnvironmentVariables[$k] = [string]$Environment[$k] }
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $timedOut = -not $p.WaitForExit($TimeoutSec * 1000)
    if ($timedOut) {
        Start-Process -FilePath "$env:SystemRoot\System32\taskkill.exe" -ArgumentList "/PID $($p.Id) /T /F" -WindowStyle Hidden -Wait
        $p.WaitForExit(10000) | Out-Null
    } else { $p.WaitForExit() }   # also flushes the redirected streams
    $text = ''
    if ($out.Wait(5000)) { $text += $out.Result }
    if ($err.Wait(5000)) { $text += "`n" + $err.Result }
    $code = if ($timedOut) { -1 } else { $p.ExitCode }
    $p.Dispose()
    return [pscustomobject]@{ Code = $code; TimedOut = $timedOut; Output = @($text -split "`r?`n" | Where-Object { $_.Trim() }) }
}

function Invoke-MbSchemaCheck {
    <#
      Runs the release's own API build with the server's settings: `check-schema` succeeds only
      when MB-Dev has exactly the migrations that build expects. Migrations are never applied.
    #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$ReleaseDir)
    $api = Join-Path $ReleaseDir 'api'
    $vars = @{
        ASPNETCORE_ENVIRONMENT       = $Config.AspNetEnvironment
        MOPBOSS_SETTINGS_FILE        = $Config.Paths.ApiSettings
        Notifications__WorkerEnabled = 'false'
        ASPNETCORE_URLS              = $null
    }
    $r = Invoke-MbNative -FilePath $Config.DotNet -Arguments @((Join-Path $api 'MopBoss.Server.dll'), 'check-schema') -WorkingDirectory $api `
        -Environment $vars -TimeoutSec $Config.SchemaCheckTimeoutSeconds
    # The command's own lines, and the startup validation summary (which never contains values).
    foreach ($line in $r.Output) {
        if ($line -match 'migration|Schema|Database unavailable|configuration is invalid|^ - ') { Write-MbLog "  check-schema: $line" }
    }
    if ($r.TimedOut) { Write-MbLog "check-schema did not finish within $($Config.SchemaCheckTimeoutSeconds) seconds and was stopped." 'FAIL' }
    return $r.Code
}

function Invoke-MbWithEnvironment {
    <# Runs a script block with some environment variables set (or removed with $null), then restores them. #>
    param([Parameter(Mandatory)][hashtable]$Variables, [Parameter(Mandatory)][scriptblock]$Script)
    $saved = @{}
    foreach ($k in $Variables.Keys) {
        $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
        [Environment]::SetEnvironmentVariable($k, $Variables[$k], 'Process')
    }
    try { & $Script }
    finally { foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') } }
}

# ---------------------------------------------------------------- hosts: IIS + Windows service, or plain processes (test harness)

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

function Stop-MbProcessFile {
    param([string]$PidFile)
    if (-not (Test-Path -LiteralPath $PidFile)) { return }
    $procId = [int](Get-Content -LiteralPath $PidFile -Raw)
    $p = Get-Process -Id $procId -ErrorAction SilentlyContinue
    if ($p) {
        Start-Process -FilePath "$env:SystemRoot\System32\taskkill.exe" -ArgumentList "/PID $procId /T /F" -WindowStyle Hidden -Wait
        if (-not $p.WaitForExit(30000)) { throw "Process $procId did not exit within 30 seconds." }
    }
    Remove-Item -LiteralPath $PidFile -Force
}

function Start-MbDetached {
    <#
      Process host mode only (test harness): starts a program through cmd.exe via ShellExecute, so
      it inherits the current environment but none of this shell's handles (a redirected child
      would otherwise keep the caller's output pipe open), with output appended to a log file.
      Returns the cmd.exe process; Stop-MbProcessFile ends the whole tree.
    #>
    param([string]$Program, [string]$Argument, [string]$WorkingDirectory, [string]$Log)
    $line = '/d /c ""{0}" {1} 1>>"{2}" 2>&1"' -f $Program, $Argument, $Log
    return Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList $line -WorkingDirectory $WorkingDirectory -WindowStyle Hidden -PassThru
}

function Stop-MbApi {
    param([Parameter(Mandatory)]$Config)
    if ($Config.HostMode -eq 'Process') { Stop-MbProcessFile (Join-Path $Config.Paths.State 'process-api.pid'); return }
    # IIS: the ASP.NET Core Module shuts the app down while app_offline.htm exists and serves that page.
    New-Item -ItemType Directory -Force -Path $Config.Paths.Api | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'templates\app_offline.htm') -Destination (Join-Path $Config.Paths.Api 'app_offline.htm') -Force
    Wait-MbFileUnlocked (Join-Path $Config.Paths.Api 'MopBoss.Server.dll')
}

function Start-MbApi {
    param([Parameter(Mandatory)]$Config)
    if ($Config.HostMode -eq 'Process') {
        New-Item -ItemType Directory -Force -Path $Config.Paths.ProcessLogs | Out-Null
        $vars = @{
            ASPNETCORE_ENVIRONMENT = $Config.AspNetEnvironment
            MOPBOSS_SETTINGS_FILE  = $Config.Paths.ApiSettings
            ASPNETCORE_URLS        = "http://127.0.0.1:$($Config.ApiPort)"
        }
        $p = Invoke-MbWithEnvironment $vars { Start-MbDetached $Config.DotNet 'MopBoss.Server.dll' $Config.Paths.Api (Join-Path $Config.Paths.ProcessLogs 'api.log') }
        Set-Content -LiteralPath (Join-Path $Config.Paths.State 'process-api.pid') -Value $p.Id
        return
    }
    $offline = Join-Path $Config.Paths.Api 'app_offline.htm'
    if (Test-Path -LiteralPath $offline) { Remove-Item -LiteralPath $offline -Force }
}

function Stop-MbWeb {
    param([Parameter(Mandatory)]$Config)
    if ($Config.HostMode -eq 'Process') { Stop-MbProcessFile (Join-Path $Config.Paths.State 'process-web.pid'); return }
    $svc = Get-Service -Name $Config.WebService
    if ($svc.Status -eq 'Stopped') { return }
    if ($svc.Status -ne 'StopPending') { $svc.Stop() }
    try { $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds($Config.StopTimeoutSeconds)) }
    catch { throw "Service $($Config.WebService) did not stop within $($Config.StopTimeoutSeconds) seconds (WinSW ends node after 15 seconds; see logs\web)." }
}

function Start-MbWeb {
    param([Parameter(Mandatory)]$Config)
    if ($Config.HostMode -eq 'Process') {
        New-Item -ItemType Directory -Force -Path $Config.Paths.ProcessLogs | Out-Null
        $vars = @{}
        $runtime = Read-MbRuntimeEnv $Config.Paths.WebRuntime
        foreach ($k in $runtime.Keys) { $vars[$k] = $runtime[$k] }
        $p = Invoke-MbWithEnvironment $vars { Start-MbDetached $Config.Node 'server.js' $Config.Paths.Web (Join-Path $Config.Paths.ProcessLogs 'web.log') }
        Set-Content -LiteralPath (Join-Path $Config.Paths.State 'process-web.pid') -Value $p.Id
        return
    }
    $svc = Get-Service -Name $Config.WebService
    if ($svc.Status -ne 'Running' -and $svc.Status -ne 'StartPending') { $svc.Start() }
    try { $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds($Config.StopTimeoutSeconds)) }
    catch { throw "Service $($Config.WebService) did not start within $($Config.StopTimeoutSeconds) seconds; see logs\web." }
}

# ---------------------------------------------------------------- switching traffic

function Invoke-MbRobocopy {
    param([string]$From, [string]$To, [string[]]$Exclude = @())
    New-Item -ItemType Directory -Force -Path $To | Out-Null
    $rc = @($From, $To, '/MIR', '/R:3', '/W:2', '/NFL', '/NDL', '/NJH', '/NJS', '/NP')
    if ($Exclude.Count -gt 0) { $rc += '/XF'; $rc += $Exclude }
    & robocopy @rc | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying $From to $To failed (robocopy exit $LASTEXITCODE)." }
}

function Wait-MbFileUnlocked {
    param([string]$Path, [int]$TimeoutSec = 90)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ($true) {
        try { $h = [System.IO.File]::Open($Path, 'Open', 'ReadWrite', 'None'); $h.Dispose(); return }
        catch {
            if ((Get-Date) -gt $deadline) { throw "The running API did not release $Path within $TimeoutSec seconds." }
            Start-Sleep -Seconds 2
        }
    }
}

function Switch-MbRelease {
    <#
      Puts a release live: API offline (app_offline.htm), website service stopped, both folders
      mirrored from the release, both started again. Needs only modify rights on api\ and web\
      and start/stop rights on the website service; no IIS configuration is changed. A marker
      records the switch so an interrupted deployment is reported and repaired by the next run.
    #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$ReleaseDir)
    $m = Read-MbManifest $ReleaseDir
    ([ordered]@{ release = $m.release; commit = $m.commit; startedAt = (Get-Date).ToUniversalTime().ToString('o'); pid = $PID } | ConvertTo-Json) |
        Set-Content -LiteralPath $Config.Paths.InProgress -Encoding UTF8
    Write-MbLog 'Taking the API offline and stopping the website.'
    Stop-MbWeb $Config
    Stop-MbApi $Config
    Write-MbLog 'Copying the release into place.'
    Invoke-MbRobocopy -From (Join-Path $ReleaseDir 'api') -To $Config.Paths.Api -Exclude @('app_offline.htm')
    Invoke-MbRobocopy -From (Join-Path $ReleaseDir 'web') -To $Config.Paths.Web
    Write-MbLog 'Starting the API and the website.'
    Start-MbApi $Config
    Start-MbWeb $Config
    Remove-Item -LiteralPath $Config.Paths.InProgress -Force
}

function Get-MbInterruptedSwitch {
    <# A switch that never finished (power loss, killed process): its marker is still there. #>
    param([Parameter(Mandatory)]$Config)
    if (Test-Path -LiteralPath $Config.Paths.InProgress) {
        return Get-Content -LiteralPath $Config.Paths.InProgress -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    return $null
}

# ---------------------------------------------------------------- content refresh and health

function Get-MbApiSetting {
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string[]]$Path)
    $node = Get-Content -LiteralPath $Config.Paths.ApiSettings -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($p in $Path) {
        if ($null -eq $node -or -not ($node.PSObject.Properties.Name -contains $p)) { return $null }
        $node = $node.$p
    }
    return $node
}

function Get-MbSecondsLeft { param([datetime]$Deadline) [int][Math]::Max(0, [Math]::Ceiling(($Deadline - (Get-Date)).TotalSeconds)) }

function Invoke-MbRevalidate {
    <# Asks the new website to drop cached content (signed exactly like the API's publish hook). #>
    param([Parameter(Mandatory)]$Config, [datetime]$Deadline = (Get-Date).AddSeconds(60))
    $secret = Get-MbApiSetting $Config @('Site', 'SharedSecret')
    if (-not $secret) { Write-MbLog 'Site:SharedSecret is not set; content refreshes within 5 minutes instead.' 'WARN'; return }
    $ts = [string][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $body = '{"reason":"deployment"}'
    $hmac = New-Object System.Security.Cryptography.HMACSHA256 (, [System.Text.Encoding]::UTF8.GetBytes([string]$secret))
    try { $sig = 'sha256=' + (($hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes("$ts.$body")) | ForEach-Object { $_.ToString('x2') }) -join '') }
    finally { $hmac.Dispose() }
    $r = Wait-MbHttp -Url "http://127.0.0.1:$($Config.WebPort)/robots.txt" -TimeoutSec (Get-MbSecondsLeft $Deadline)
    if ($r.Status -ne 200) { Write-MbLog 'Website not answering; content refresh skipped (the health check reports it).' 'WARN'; return }
    $r = Invoke-MbHttp -Url "http://127.0.0.1:$($Config.WebPort)/hooks/revalidate" -Method POST -Body $body `
        -Headers @{ 'Content-Type' = 'application/json'; 'X-MB-Timestamp' = $ts; 'X-MB-Signature' = $sig }
    if ($r.Status -eq 204) { Write-MbLog 'Website content cache refreshed.' 'OK' }
    else { Write-MbLog "Content refresh answered $($r.Status); content refreshes within 5 minutes instead." 'WARN' }
}

function Test-MbDeployment {
    <#
      Checks the live API and website on their loopback ports. Returns a list of failures (empty =
      healthy). Waiting for the API and the website to come up shares one deadline.
    #>
    param([Parameter(Mandatory)]$Config, $Manifest, [Nullable[datetime]]$Deadline)
    if (-not $Deadline) { $Deadline = (Get-Date).AddSeconds($Config.HealthTimeoutSeconds) }
    $fail = New-Object System.Collections.Generic.List[string]
    $api = "http://127.0.0.1:$($Config.ApiPort)"
    $web = "http://127.0.0.1:$($Config.WebPort)"
    $proxied = @{ 'X-Forwarded-Proto' = 'https' }   # as the reverse proxy sends it

    $live = Wait-MbHttp -Url "$api/health/live" -Headers $proxied -TimeoutSec (Get-MbSecondsLeft $Deadline)
    if ($live.Status -ne 200) { $fail.Add("API liveness answered $($live.Status) $($live.Error)") }
    else {
        $ready = Invoke-MbHttp -Url "$api/health/ready" -Headers $proxied
        if ($ready.Status -ne 200) { $fail.Add("API readiness: $($ready.Status) $($ready.Body)") }
        elseif ($ready.Body -ne 'Healthy') { Write-MbLog "API readiness is $($ready.Body) (for example unsent notifications); not a deployment failure." 'WARN' }
        else { Write-MbLog 'API ready: Healthy (database reachable, schema matches).' 'OK' }
    }

    if ($Manifest) {
        $dll = Join-Path $Config.Paths.Api 'MopBoss.Server.dll'
        $ver = (Get-Item -LiteralPath $dll).VersionInfo.ProductVersion
        if ($ver -notlike "*$($Manifest.commit)*") { $fail.Add("Live API version $ver is not commit $($Manifest.commit).") }
        else { Write-MbLog "Live API build: $ver" 'OK' }
    }

    $page = Wait-MbHttp -Url "$web/" -TimeoutSec (Get-MbSecondsLeft $Deadline)
    if ($page.Status -ne 200) { $fail.Add("Website / answered $($page.Status) $($page.Error)") }
    else {
        Write-MbLog 'Website / answered 200.' 'OK'
        if ($Manifest -and $page.Body -notmatch [regex]::Escape([string]$Manifest.web.buildId)) {
            $fail.Add('The website answering on its port is not the new build (its build id is not in the page).')
        }
        $asset = [regex]::Match($page.Body, '/_next/static/[^"''\s<>\\]+?\.(js|css)').Value
        if (-not $asset) { $fail.Add('No /_next/static asset referenced by the home page.') }
        else {
            $a = Invoke-MbHttp -Url "$web$asset"
            if ($a.Status -ne 200) { $fail.Add("Static asset $asset answered $($a.Status).") } else { Write-MbLog 'Static assets served.' 'OK' }
        }
        $img = [regex]::Match($page.Body, '/_next/image\?url=[^"''\s<>\\]+').Value
        if (-not $img) { $fail.Add('No optimised image referenced by the home page.') }
        else {
            $i = Invoke-MbHttp -Url ($web + [System.Net.WebUtility]::HtmlDecode($img)) -Headers @{ Accept = 'image/avif,image/webp,image/*' }
            if ($i.Status -ne 200 -or $i.Headers['Content-Type'] -notlike 'image/*') { $fail.Add("Image optimisation answered $($i.Status) $($i.Headers['Content-Type']).") }
            else { Write-MbLog "Image optimisation works ($($i.Headers['Content-Type']))." 'OK' }
        }
    }
    foreach ($p in '/contact', '/services', '/about', '/gallery', '/admin') {
        $r = Invoke-MbHttp -Url "$web$p"
        if ($r.Status -ne 200) { $fail.Add("Website $p answered $($r.Status).") }
    }
    $q = Invoke-MbHttp -Url "$web/quote"
    if ($q.Status -notin 301, 307, 308 -or $q.Headers['Location'] -notlike '*/contact') { $fail.Add("/quote does not redirect to /contact ($($q.Status)).") }
    $robots = Invoke-MbHttp -Url "$web/robots.txt"
    if ($robots.Status -ne 200 -or $robots.Body -notmatch '(?m)^Disallow: /\s*$') { $fail.Add('robots.txt does not keep crawlers out.') }
    $hook = Invoke-MbHttp -Url "$web/hooks/revalidate" -Method POST -Body '{}' -Headers @{ 'Content-Type' = 'application/json' }
    if ($hook.Status -ne 404) { $fail.Add("An unsigned refresh request answered $($hook.Status) (expected 404).") }
    if ($fail.Count -eq 0) { Write-MbLog 'Pages, redirect, robots.txt and the refresh hook check out.' 'OK' }
    return ,$fail
}

# ---------------------------------------------------------------- the deployment itself

function Invoke-MbDeployment {
    <#
      Checks order and access guard, validates the database, switches traffic, refreshes content
      and checks health. If anything after the switch fails, the previous release is put back
      (only if its own schema check passes; migrations are never reversed). Returns $true when
      the release is live and healthy.
    #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$ReleaseDir, [string]$Source = 'manual',
          [switch]$Rollback, [switch]$Restore)
    $m = Read-MbManifest $ReleaseDir
    Test-MbReleaseFiles $ReleaseDir
    $state = Get-MbState $Config
    $previous = $null
    if ($state) {
        # Redeploying the live release (repair) keeps the release before it as the rollback target.
        if ($state.release -ne $m.release) { $previous = $state.release } elseif ($state.previous) { $previous = $state.previous }
    }
    Write-MbLog ('Release {0}: commit {1} (sequence {2}, {3}), built {4}.' -f $m.release, $m.commit, $m.sequence, $m.mode, $m.builtAt)

    $guard = Test-MbAccessGuard $Config
    if ($guard.Count -gt 0) {
        foreach ($g in $guard) { Write-MbLog $g 'FAIL' }
        Write-MbLog 'The site is not restricted to testers; nothing was deployed (fail closed).' 'FAIL'
        Save-MbState $Config $m 'refused-access-guard' -Previous $previous -Source $Source
        return $false
    }

    $order = Test-MbDeploymentOrder $Config $m -Rollback:($Rollback -or $Restore)
    if ($order) {
        Write-MbLog "Refused: $order." 'FAIL'
        Save-MbState $Config $m 'refused-order' -Previous $previous -Source $Source -Note $order
        return $false
    }
    if ($state -and $m.commit -ne $state.commit -and ($Rollback -or $Restore -or $m.mode -eq 'rollback')) {
        Write-MbLog "Explicit rollback from $($state.commit) to $($m.commit)." 'WARN'
    }

    $interrupted = Get-MbInterruptedSwitch $Config
    if ($interrupted) { Write-MbLog "An earlier switch to $($interrupted.release) did not finish; this run replaces both folders completely." 'WARN' }

    Write-MbLog 'Checking that MB-Dev has exactly the migrations this build expects (nothing is applied).'
    $code = Invoke-MbSchemaCheck $Config $ReleaseDir
    if ($code -ne 0) {
        Write-MbLog "The database is not compatible with this release (check-schema exit $code). Traffic was not switched." 'FAIL'
        Save-MbState $Config $m 'refused-schema' -Previous $previous -Source $Source
        return $false
    }
    Write-MbLog 'Database schema matches this release.' 'OK'

    Switch-MbRelease $Config $ReleaseDir
    $deadline = (Get-Date).AddSeconds($Config.HealthTimeoutSeconds)
    Invoke-MbRevalidate $Config -Deadline $deadline
    $failures = Test-MbDeployment $Config $m -Deadline $deadline
    if ($failures.Count -eq 0) {
        $outcome = 'deployed'; if ($Restore) { $outcome = 'restored' }
        Save-MbState $Config $m $outcome -Previous $previous -Source $Source
        Write-MbLog "Release $($m.release) (commit $($m.commit)) is live and healthy." 'OK'
        Remove-MbOldReleases $Config
        return $true
    }

    foreach ($f in $failures) { Write-MbLog $f 'FAIL' }
    Save-MbState $Config $m 'failed-health' -Previous $previous -Source $Source
    if (-not $previous) { Write-MbLog 'No previous release to restore. The failed release stays in place.' 'FAIL'; return $false }
    $prevDir = Join-Path $Config.Paths.Releases $previous
    if (-not (Test-Path -LiteralPath $prevDir)) { Write-MbLog "Previous release $previous is no longer on disk." 'FAIL'; return $false }

    Write-MbLog "Restoring the previous release $previous automatically."
    $pm = Read-MbManifest $prevDir
    Test-MbReleaseFiles $prevDir
    if ((Invoke-MbSchemaCheck $Config $prevDir) -ne 0) {
        Write-MbLog "The previous release does not match the database schema either; leaving $($m.release) in place for investigation." 'FAIL'
        return $false
    }
    Switch-MbRelease $Config $prevDir
    $deadline = (Get-Date).AddSeconds($Config.HealthTimeoutSeconds)
    Invoke-MbRevalidate $Config -Deadline $deadline
    $again = Test-MbDeployment $Config $pm -Deadline $deadline
    if ($again.Count -eq 0) {
        # The failed release is never the rollback target: keep the one before the restored release.
        $keep = $null; if ($state -and $state.previous -and $state.previous -ne $m.release) { $keep = $state.previous }
        Save-MbState $Config $pm 'restored' -Previous $keep -Source 'automatic-rollback' -Note "replaced failed release $($m.release)"
        Write-MbLog "Previous release $previous restored and healthy." 'WARN'
    } else {
        foreach ($f in $again) { Write-MbLog $f 'FAIL' }
        Write-MbLog 'The previous release is not healthy either. See Troubleshooting in README.md.' 'FAIL'
    }
    return $false
}

# ---------------------------------------------------------------- GitHub (pull model: the server asks GitHub; GitHub never reaches the server)

function Get-MbGitHubToken {
    param([Parameter(Mandatory)]$Config)
    Add-Type -AssemblyName System.Security
    $bytes = [System.IO.File]::ReadAllBytes($Config.Paths.Token)
    $plain = [System.Security.Cryptography.ProtectedData]::Unprotect($bytes, [System.Text.Encoding]::UTF8.GetBytes('MopBoss-Dev-Deploy'), 'LocalMachine')
    return [System.Text.Encoding]::UTF8.GetString($plain)
}

function Set-MbGitHubToken {
    <# Stores the agent's token with DPAPI (machine scope) in a file only the deploy account and administrators can read (ACL set by Install). #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][System.Security.SecureString]$Token)
    Add-Type -AssemblyName System.Security
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Token)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    $enc = [System.Security.Cryptography.ProtectedData]::Protect([System.Text.Encoding]::UTF8.GetBytes($plain), [System.Text.Encoding]::UTF8.GetBytes('MopBoss-Dev-Deploy'), 'LocalMachine')
    New-Item -ItemType Directory -Force -Path $Config.Paths.Agent | Out-Null
    [System.IO.File]::WriteAllBytes($Config.Paths.Token, $enc)
}

function Invoke-MbGitHub {
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$Token, [Parameter(Mandatory)][string]$Path,
          [string]$Method = 'GET', $Body)
    $headers = @{
        Authorization          = "Bearer $Token"
        Accept                 = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
    }
    $p = @{ Uri = "https://api.github.com/repos/$($Config.Repository)/$Path"; Method = $Method; Headers = $headers; UseBasicParsing = $true; UserAgent = 'mopboss-dev-deploy-agent'; TimeoutSec = $Config.GitHubTimeoutSeconds }
    if ($null -ne $Body) { $p.Body = ($Body | ConvertTo-Json -Depth 5 -Compress); $p.ContentType = 'application/json' }
    return Invoke-RestMethod @p
}

function Save-MbGitHubArtifact {
    <# Downloads an Actions artifact. GitHub redirects to storage; the token is not sent there. #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)][string]$Token, [Parameter(Mandatory)][long]$ArtifactId, [Parameter(Mandatory)][string]$OutFile)
    $req = [System.Net.HttpWebRequest]::Create("https://api.github.com/repos/$($Config.Repository)/actions/artifacts/$ArtifactId/zip")
    $req.AllowAutoRedirect = $false
    $req.Timeout = $Config.GitHubTimeoutSeconds * 1000
    $req.UserAgent = 'mopboss-dev-deploy-agent'
    $req.Headers['Authorization'] = "Bearer $Token"
    $req.Headers['X-GitHub-Api-Version'] = '2022-11-28'
    try { $res = $req.GetResponse() } catch [System.Net.WebException] { $res = $_.Exception.Response; if (-not $res) { throw } }
    try {
        if ([int]$res.StatusCode -ne 302) { throw "Artifact download answered $([int]$res.StatusCode)." }
        $location = $res.Headers['Location']
    } finally { $res.Dispose() }
    Invoke-WebRequest -Uri $location -OutFile $OutFile -UseBasicParsing -UserAgent 'mopboss-dev-deploy-agent' -TimeoutSec $Config.DownloadTimeoutSeconds
}

function Test-MbGitHubDeployment {
    <#
      Decides whether a GitHub deployment may be processed. Pure (no network), so every rule is
      testable. Returns $null when acceptable, otherwise the reason. Checked: created by the
      workflow (github-actions[bot]) for this environment and task, not processed before, not
      stale, an exact commit, and a payload naming a run of deploy-dev.yml on the protected
      branch in this repository, started by workflow_dispatch, whose artifact belongs to that run.
    #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)]$Deployment, $Run, $Artifact,
          [string[]]$Processed = @(), [datetime]$Now = (Get-Date).ToUniversalTime())
    $d = $Deployment
    if ($Processed -contains [string]$d.id) { return "deployment $($d.id) was already processed (replay refused)" }
    if ($d.creator.login -ne 'github-actions[bot]') { return "deployment $($d.id) was not created by the deploy workflow (creator $($d.creator.login))" }
    if ($d.environment -ne $Config.Environment -or $d.task -ne $Config.DeploymentTask) { return 'wrong environment or task' }
    if ($d.ref -notmatch '^[0-9a-f]{40}$' -or $d.sha -ne $d.ref) { return 'the deployment does not name an exact commit SHA' }
    $created = [datetime]::Parse([string]$d.created_at, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]'AdjustToUniversal,AssumeUniversal')
    if (($Now - $created).TotalMinutes -gt $Config.MaxDeploymentAgeMinutes) { return "deployment $($d.id) is older than $($Config.MaxDeploymentAgeMinutes) minutes (stale); run the workflow again" }
    $p = $d.payload
    if (-not $p -or -not ($p.PSObject.Properties.Name -contains 'run_id') -or -not ($p.PSObject.Properties.Name -contains 'artifact_id') -or
        [string]$p.sha256 -notmatch '^[0-9a-f]{64}$' -or [string]$p.mode -notin 'forward', 'rollback') { return 'the deployment payload is incomplete' }
    if (-not $Run) { return 'workflow run not found' }
    if ($Run.id -ne [int64]$p.run_id) { return 'payload run id does not match the run' }
    if ($Run.path -ne $Config.Workflow) { return "the run is not $($Config.Workflow) (got $($Run.path))" }
    if ($Run.head_branch -ne $Config.WorkflowBranch) { return "the workflow ran from $($Run.head_branch), not $($Config.WorkflowBranch)" }
    if ($Run.event -ne 'workflow_dispatch') { return "the run was triggered by $($Run.event), not a manual dispatch" }
    if ($Run.repository.full_name -ne $Config.Repository -or $Run.head_repository.full_name -ne $Config.Repository) { return 'the run belongs to another repository' }
    if (-not $Artifact) { return 'artifact not found' }
    if ($Artifact.id -ne [int64]$p.artifact_id) { return 'payload artifact id does not match' }
    if ($Artifact.expired) { return 'the artifact has expired' }
    if ($Artifact.workflow_run.id -ne $Run.id) { return 'the artifact was not produced by this run' }
    if ($Artifact.name -notmatch '^mopboss-dev-[A-Za-z0-9._-]+$') { return 'unexpected artifact name' }
    return $null
}

function Test-MbManifestMatch {
    <# The attested bundle must describe exactly what the approved deployment names. Returns $null or the reason. #>
    param([Parameter(Mandatory)]$Config, [Parameter(Mandatory)]$Manifest, [Parameter(Mandatory)]$Deployment)
    if ($Manifest.commit -ne $Deployment.sha) { return "bundle commit $($Manifest.commit) is not the approved commit $($Deployment.sha)" }
    if ([int64]$Manifest.workflowRunId -ne [int64]$Deployment.payload.run_id) { return 'bundle was built by a different workflow run' }
    if ($Manifest.repository -ne $Config.Repository) { return 'bundle names another repository' }
    if ($Manifest.mode -ne $Deployment.payload.mode) { return 'bundle mode differs from the approved mode' }
    if ($Manifest.release -ne $Deployment.payload.release) { return 'bundle release differs from the approved release' }
    return $null
}

function Test-MbAttestation {
    <#
      The bundle must carry GitHub's signed build provenance: built by deploy-dev.yml in this
      repository, running from the protected workflow branch, on a GitHub-hosted runner.
    #>
    param([Parameter(Mandatory)]$Config, [string]$Token, [Parameter(Mandatory)][string]$File)
    if (-not (Test-Path -LiteralPath $Config.GitHubCli)) { throw "GitHub CLI not found at $($Config.GitHubCli); it is needed to verify build provenance." }
    $vars = @{ GH_TOKEN = $Token; GH_PROMPT_DISABLED = '1' }
    if (-not $Token) { $vars.Remove('GH_TOKEN') }
    $r = Invoke-MbNative -FilePath $Config.GitHubCli -Environment $vars -TimeoutSec $Config.AttestationTimeoutSeconds -Arguments @(
        'attestation', 'verify', $File, '--repo', $Config.Repository,
        '--signer-workflow', "github.com/$($Config.Repository)/$($Config.Workflow)",
        '--source-ref', "refs/heads/$($Config.WorkflowBranch)", '--deny-self-hosted-runners')
    foreach ($l in $r.Output) { Write-MbLog "  attestation: $l" }
    if ($r.TimedOut) { throw "Build provenance verification did not finish within $($Config.AttestationTimeoutSeconds) seconds. The bundle was not deployed." }
    if ($r.Code -ne 0) { throw 'Build provenance could not be verified. The bundle was not deployed.' }
    Write-MbLog 'Build provenance verified (deploy-dev.yml on the protected branch, GitHub-hosted runner).' 'OK'
}

Export-ModuleMember -Function *-Mb*
