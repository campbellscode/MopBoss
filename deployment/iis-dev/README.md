# Mop Boss hosted development site (dev.mopboss513.com)

One-click publishing from Visual Studio to IIS on the Windows VPS, against the MB-Dev database.

| File | Runs where | Purpose |
| --- | --- | --- |
| `../../MopBoss.Server/Properties/PublishProfiles/MopBoss-Dev.pubxml` | Visual Studio | **Publish**: builds and Web Deploys the API and the website |
| `Build-MopBossDevWeb.ps1` | your PC (called by the profile) | Builds the Next.js website as an IIS site folder |
| `Install-MopBossDev.ps1` | VPS, administrator | One-time, repeatable server setup, step by step |
| `Test-MopBossDev.ps1` | VPS | Read-only health and safety check |
| `MopBossDev.psm1` | (module) | Shared settings and helpers; Windows PowerShell 5.1, ASCII only |
| `templates\` | | Proxy `web.config`, API settings, website settings, website `web.config` and start script |

## 1. Publishing

In Visual Studio: right-click **MopBoss.Server** > **Publish** > profile **MopBoss-Dev** > **Publish**.
The first time, enter the `mopboss-deploy` password and tick *Save password* (Visual Studio keeps
it encrypted in `MopBoss-Dev.pubxml.user`, which git ignores). If Visual Studio asks about the
server's certificate, accept it as you do for your other sites.

What happens:

1. **Website build** on your PC: `mopboss.client` is copied to `artifacts\iis-dev\web-src`
   (without `node_modules`, `.next`, `.env*` files or test output, so a running `next dev` is not
   disturbed), `npm ci` runs when `package-lock.json` changed, then `next build` (standalone) with the
   development site's public settings. The result, with the IIS `web.config` and `mopboss-start.js`,
   is laid out in `artifacts\iis-dev\web`.
2. **API build** (Release, win-x64, framework-dependent). The publish stops if the output contains
   a certificate, key, `secrets.json`, `.env` or `appsettings.Development.json`.
3. **Web Deploy of the API** to IIS site `MopBoss-Dev-API`, then **of the website** to IIS site
   `MopBoss-Dev-Web`. Web Deploy puts `app_offline.htm` in each site while it copies and removes it
   afterwards, so IIS stops and restarts each app by itself. Files that are no longer part of the
   build are removed from the server.
4. Visual Studio opens `https://dev.mopboss513.com`.

The same from a command line: `dotnet publish MopBoss.Server -p:PublishProfile=MopBoss-Dev -p:Password=<password>`.

**Database.** Publishing never changes MB-Dev. When a build needs a new migration, apply it to MB-Dev
yourself **before** publishing (`database/Invoke-MopBossMigration.ps1`); otherwise the API reports
not-ready (`Test-MopBossDev.ps1`, Command Center > Readiness) until you do.

## 2. Server layout and security

```
C:\MopBoss-Dev\
  api\           API (IIS site MopBoss-Dev-API, http://127.0.0.1:5100, ASP.NET Core in-process)
  web\           website (IIS site MopBoss-Dev-Web, http://127.0.0.1:3100, node via the ASP.NET Core Module)
  config\        api.settings.json, web.runtime.env, dataprotection.pfx, tester-ips.txt, deploy.psd1 (optional)
  data\media\    uploaded photos         data\web\  website content snapshot
  logs\web\      website (node) output   state\     scratch for the Proxy step
  backups\proxy\ previous proxy web.config files
```

Public traffic: `https://dev.mopboss513.com` -> IIS site `dev.mopboss513` (`C:\inetpub\sites\dev.mopboss513`,
tester IP allowlist, HTTPS only, noindex) -> `/api/*` and `/media/*` to `127.0.0.1:5100`, everything
else to `127.0.0.1:3100`. `/health*` and `/hooks/revalidate` are not public. Ports 5100 and 3100 are
loopback-only and must not be opened in the firewall. Publishing never touches `dev.mopboss513`.

| Identity | Can | Cannot |
| --- | --- | --- |
| `mopboss-deploy` (local user, **not an administrator**, publishes with Web Deploy) | change files in `api\` and `web\`, through Web Deploy, on the two sites it is permitted on | read any setting or secret, change IIS configuration, the proxy, other sites or folders, log on locally or by RDP |
| `IIS AppPool\MopBoss-Dev-API` | read `api\`, `api.settings.json`, `dataprotection.pfx`; change `data\media` | change its own code, read the website's settings |
| `IIS AppPool\MopBoss-Dev-Web` | read `web\`, `web.runtime.env`; change `data\web`, `logs\web` | change its own code, read the API's settings |
| Administrators (you) | everything; run `Install-MopBossDev.ps1` | |

* **No secrets leave the server or enter the repository.** The environment (`HostedDevelopment`),
  the MB-Dev connection (least-privilege login `mbdev_runtime`), SMTP, the site secret and the Data
  Protection certificate live in `C:\MopBoss-Dev\config`. The API's pool points to
  `api.settings.json` (`MOPBOSS_SETTINGS_FILE`); the website's `web.config` points to
  `web.runtime.env`, which `mopboss-start.js` reads when IIS starts node. The deployed files contain
  only public build settings (`NEXT_PUBLIC_*`).
* **Web Deploy delegation is narrow.** `-Step WebDeploy` gives `mopboss-deploy` IIS Manager
  Permissions on `MopBoss-Dev-API` and `MopBoss-Dev-Web` only, and (if your server has no such rule
  yet) one delegation rule that lets permitted non-administrators copy content, as themselves, to
  the sites they are permitted on. File permissions then limit it to `api\` and `web\`.

## 3. Server setup (once)

Prerequisites on the VPS: IIS with *IP and Domain Restrictions* and *Application Initialization*,
URL Rewrite 2.1, ARR 3.0, the .NET 10 Hosting Bundle, Node.js 22 LTS (`C:\Program Files\nodejs`),
Web Deploy 3.6+ with the Web Management Service accepting remote connections (as for your other
sites). WinSW and the GitHub CLI are not needed.

Copy this folder to the server (for example `C:\MopBoss-Setup\iis-dev`), open **Windows PowerShell
as administrator** there, and run:

```powershell
.\Install-MopBossDev.ps1                                  # read-only preflight
$pw = Read-Host -AsSecureString 'Password for mopboss-deploy'
New-LocalUser -Name mopboss-deploy -Password $pw -PasswordNeverExpires -UserMayNotChangePassword -Description 'Mop Boss dev Web Deploy (no admin)'
.\Install-MopBossDev.ps1 -Step Folders
.\Install-MopBossDev.ps1 -Step Settings                   # then edit config\api.settings.json and config\tester-ips.txt
.\Install-MopBossDev.ps1 -Step ApiSite
.\Install-MopBossDev.ps1 -Step WebSite
.\Install-MopBossDev.ps1 -Step Proxy -EnableArrProxy      # -EnableArrProxy only if ARR proxy is off
.\Install-MopBossDev.ps1 -Step WebDeploy
```

* Do not add `mopboss-deploy` to any group. In *Local Security Policy > User Rights Assignment* add it
  to **Deny log on locally** and **Deny log on through Remote Desktop Services**.
* `Settings` creates (never overwrites) `api.settings.json` with a generated site secret and the
  Data Protection certificate `dataprotection.pfx`, `web.runtime.env` with the same site secret, and
  `tester-ips.txt`. In `api.settings.json` fill in the SQL server and the `mbdev_runtime` password
  (and optionally SMTP, which then requires `DevelopmentRecipientOverride`). **Back up
  `dataprotection.pfx` and `api.settings.json`** to your password manager or an encrypted store.
* Keep the existing HTTPS certificate on `dev.mopboss513` (preflight shows its expiry).

Then publish from Visual Studio (section 1) and run `.\Install-MopBossDev.ps1` and
`.\Test-MopBossDev.ps1 -Public` on the server.

To change server settings (ports, paths), create `C:\MopBoss-Dev\config\deploy.psd1`, for example
`@{ ApiPort = 5101 }`; unknown keys are refused. Ports and paths baked into the website's
`web.config` are parameters of `Build-MopBossDevWeb.ps1`.

## 4. Who can reach the site

1. Get the tester's public IPv4 address (for example from `https://ifconfig.me`).
2. Edit `C:\MopBoss-Dev\config\tester-ips.txt`: one entry per line, `203.0.113.7` or a network
   `203.0.113.0 255.255.255.0`; `#` comments allowed. Remove people who no longer test.
3. `.\Install-MopBossDev.ps1 -Step Proxy` validates every line, refuses an empty list or an
   all-addresses entry, checks the result with the access guard, backs up the old `web.config`, and
   only then replaces it (no restart needed). Everyone else gets **404**.

Every response carries `X-Robots-Tag: noindex, nofollow, noarchive`, `robots.txt` disallows
everything, and the website adds the same header itself outside production.

## 5. Local development (F5) and the Data Protection key ring

**Today** local F5 (`Development`, user secrets) uses the VPS MB-Dev database. Once the hosted site
runs, MB-Dev should be used by the hosted site only. Before the first publish, when you choose to
(nothing has been changed for you):

1. Create a local SQL Server database named `MB-Dev` (the `Development` guard requires that name).
2. Apply the migrations to it yourself and create a least-privilege login with `database/least-privilege.sql`.
3. Point user secrets at it (`dotnet user-secrets set "ConnectionStrings:MopBoss" "<local connection>"`
   in `MopBoss.Server`) and provision a local admin with `dotnet run -- provision-admin`.
4. Leave the VPS administrator accounts and the MB-Dev key ring as they are.

Why: admin sign-in cookies, set-up links and MFA cookies are protected with Data Protection keys
stored in MB-Dev. MB-Dev holds one key created by local F5 without certificate protection (activated
2026-11-28, expires 2027-02-26). The hosted site reads it normally (no one is signed out). Around
2027-02-24 the hosted site creates new keys **encrypted with the certificate**; local F5 has no
certificate, so if it still used MB-Dev then it could not read them. Do **not** delete keys.

## 6. Troubleshooting

| Symptom | What to do |
| --- | --- |
| Publish: `ERROR_USER_UNAUTHORIZED` / 401 | Wrong `mopboss-deploy` password, or the Web Management Service accepts IIS Manager credentials only (allow Windows credentials). If the name is not accepted, use `<server name>\mopboss-deploy`. |
| Publish: `ERROR_USER_NOT_AUTHORIZED_FOR_*` | Run `-Step WebDeploy` again (permissions or delegation rule missing). |
| Publish: `ERROR_DESTINATION_NOT_REACHABLE` | Web Management Service stopped, or port 8172 not reachable from your PC. |
| Publish: `ERROR_FILE_IN_USE` | Rare; publish again (Web Deploy takes the site offline first). |
| Site offline after an interrupted publish | `app_offline.htm` left in `api\` or `web\`: publish again (or delete it). |
| Website 502.5 | `C:\MopBoss-Dev\logs\web\node_*.log`; usually `web.runtime.env` missing or unreadable (run `-Step WebSite`). |
| API 500.30 / not ready | Event Viewer > Application (IIS AspNetCore Module V2); `api.settings.json`; pending migrations. |
| Everyone gets 404 | Their address is not in `tester-ips.txt` (section 4). |
| Everyone gets 500.19 | IP and Domain Restrictions missing or `ipSecurity` locked: install `Web-IP-Security`, run `-Step Proxy`. |
