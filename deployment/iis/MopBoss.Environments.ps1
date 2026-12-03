# The two hosted Mop Boss environments: the ONLY place deployment scripts get site names, folders,
# ports, databases and logins from. Every script takes -Environment Dev|Prod and refuses to act on
# the other environment's site, folders or database. No IP addresses, user names or secrets here
# (the repository is public); secrets live only in each environment's config folder on the server.
# Dot-source it:  . (Join-Path $PSScriptRoot 'MopBoss.Environments.ps1')

function Get-MopBossEnvironment {
    param([Parameter(Mandatory)][ValidateSet('Dev', 'Prod')][string]$Name)
    $common = @{
        SqlServer = 'localhost\SQLEXPRESS'   # SQL Server on the same machine as IIS
        Node      = 'C:\Program Files\nodejs\node.exe'
    }
    $e = switch ($Name) {
        'Dev' {
            @{
                Name = 'Dev'; Label = 'DEVELOPMENT'; PublishProfile = 'MopBoss-Dev'
                SiteName = 'dev.mopboss513'; LegacySiteName = $null; SitePath = 'C:\inetpub\sites\dev.mopboss513'
                HostName = 'dev.mopboss513.com'; RedirectHosts = @(); SiteUrl = 'https://dev.mopboss513.com'
                Root = 'C:\MopBoss-Dev'; ApiPool = 'MopBoss-Dev-API'; SitePool = 'MopBoss-Dev'
                ApiPort = 5100; WebPort = 3100
                AspNetEnvironment = 'HostedDevelopment'; DeployEnv = 'development'
                Database = 'MB-Dev'; RuntimeLogin = 'mbdev_runtime'; MigrationLogin = 'mbdev_migrator'; MigrationTarget = 'Development'
                NoIndex = $true; IisHsts = $true; RequireTestInbox = $true
                PoolIdentity = $null          # unchanged (tracked as a separate remediation task)
                Other = 'Prod'
            }
        }
        'Prod' {
            @{
                Name = 'Prod'; Label = 'PRODUCTION'; PublishProfile = 'MopBoss-Prod'
                SiteName = 'mopboss513'; LegacySiteName = 'Mop Boss 513'; SitePath = 'C:\inetpub\sites\mopboss513'
                HostName = 'mopboss513.com'; RedirectHosts = @('www.mopboss513.com'); SiteUrl = 'https://mopboss513.com'
                Root = 'C:\MopBoss-Prod'; ApiPool = 'MopBoss-Prod-API'; SitePool = 'MopBoss-Prod'
                ApiPort = 5200; WebPort = 3200
                AspNetEnvironment = 'Production'; DeployEnv = 'production'
                Database = 'MB-Prod'; RuntimeLogin = 'mbprod_runtime'; MigrationLogin = 'mbprod_migrator'; MigrationTarget = 'Production'
                NoIndex = $false; IisHsts = $false   # the website and API send HSTS themselves (no includeSubDomains)
                RequireTestInbox = $false
                PoolIdentity = 'ApplicationPoolIdentity'
                Other = 'Dev'
            }
        }
    }
    $e += $common
    $e.Config = Join-Path $e.Root 'config'
    $e.Settings = Join-Path $e.Config 'api.settings.json'
    $e.Runtime = Join-Path $e.Config 'web.runtime.env'
    $e.Pfx = Join-Path $e.Config 'dataprotection.pfx'
    $e.ApiPath = Join-Path $e.SitePath 'api'
    $e.History = Join-Path $e.Root 'logs\deployment-history.md'
    return [pscustomobject]$e
}

# Throws if a value belongs to the other environment (site, folder, database or login).
function Assert-MopBossNotOther {
    param([Parameter(Mandatory)]$Environment, [string]$Value, [string]$What)
    if (-not $Value) { return }
    $o = Get-MopBossEnvironment $Environment.Other
    foreach ($bad in @($o.SiteName, $o.LegacySiteName, $o.SitePath, $o.Root, $o.Database, $o.RuntimeLogin, $o.MigrationLogin, $o.HostName) | Where-Object { $_ }) {
        if ($Value -ieq $bad -or $Value.StartsWith("$bad\", [StringComparison]::OrdinalIgnoreCase)) {
            throw "$What '$Value' belongs to $($o.Label); this is $($Environment.Label). Nothing was changed."
        }
    }
}
