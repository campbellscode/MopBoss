# Mop Boss hosted development site (dev.mopboss513.com)

One-click publishing from Visual Studio into the existing IIS site `dev.mopboss513`, against MB-Dev.

| File | Runs where | Purpose |
| --- | --- | --- |
| `../../MopBoss.Server/Properties/PublishProfiles/MopBoss-Dev.pubxml` | Visual Studio | **Publish**: builds and Web Deploys the API and the website |
| `Build-MopBossDevWeb.ps1` | your PC (called by the profile) | Builds the Next.js website for the site root |
| `Repair-MopBossDev.ps1` | VPS, administrator | One-time, repeatable server setup; `-Verify` checks the running site |
| `templates\` | | Website `web.config` and start script (added to every website build) |

## Layout

```
IIS site dev.mopboss513   https://dev.mopboss513.com   C:\inetpub\sites\dev.mopboss513
  /       website (Next.js, node run by the ASP.NET Core Module)          site's own pool
  /api    API (ASP.NET Core child application, C:\...\dev.mopboss513\api)  pool MopBoss-Dev-API
  loopback bindings 127.0.0.1:5100 and 127.0.0.1:3100: the server's own calls only
C:\MopBoss-Dev
  config\  api.settings.json, web.runtime.env, dataprotection.pfx, tester-ips.txt   (never published)
  data\    media\ (uploaded photos), web\ (website content snapshot)
  logs\    web\ (node output), repair-*.log      backups\  copies made by Repair-MopBossDev.ps1
```

Access rules live in IIS's own configuration for the site, not in any published file: tester IP
allowlist (everyone else gets 404), HTTPS only, one host name, `X-Robots-Tag: noindex`, HSTS,
`/health*` and `/hooks/revalidate` hidden, `/media/*` served by the API.

## Publishing

Visual Studio: **MopBoss.Server > Publish > MopBoss-Dev > Publish**. The first time, open the
profile's settings and enter the Web Deploy user name and password you use for your other sites
(*Save password* keeps it encrypted in `MopBoss-Dev.pubxml.user`, which git ignores).

1. The website is built on your PC (`artifacts\iis-dev\web`; `.env*` files are never used).
2. The API is built and checked: no certificate, key, `secrets.json`, `.env` or development settings.
3. Web Deploy copies the API to `dev.mopboss513/api`, then the website to the site root, each with
   `app_offline.htm` while copying (IIS restarts both). Nothing is deleted on the server.

Publishing never changes MB-Dev: apply new migrations yourself **before** publishing a build that
needs them. Secrets, the environment (`HostedDevelopment`) and the MB-Dev connection come only from
`C:\MopBoss-Dev\config`.

## Server setup (once)

On the VPS, in an **elevated Windows PowerShell**:

```powershell
.\Repair-MopBossDev.ps1
```

It keeps everything already configured (settings, certificate, photos, tester list) and creates only
what is missing, asking for the SQL server and `mbdev_runtime` password or tester addresses only if
they don't exist yet. It removes the earlier separate `MopBoss-Dev-API` / `MopBoss-Dev-Web` site
definitions (folders are kept), backs up IIS configuration first, and gives the Web Deploy account of
your other sites access to `dev.mopboss513`. If several accounts publish your other sites it asks you
to name one: `.\Repair-MopBossDev.ps1 -PublishUser 'SERVER\name'`.

After publishing: `.\Repair-MopBossDev.ps1 -Verify`.

**Tester addresses:** edit `C:\MopBoss-Dev\config\tester-ips.txt` (one address, or `network mask`, per
line) and run `.\Repair-MopBossDev.ps1` again.

## Local development (F5) and the Data Protection key ring

Local F5 currently uses the VPS MB-Dev database. Before around 2027-02-24, move local F5 to a local
database named `MB-Dev` (user secrets): from then on the hosted site creates Data Protection keys
encrypted with `dataprotection.pfx`, which local F5 cannot read. Do not delete keys.

## Troubleshooting

| Symptom | What to do |
| --- | --- |
| Publish: 401 / `ERROR_USER_UNAUTHORIZED` | Wrong user name or password in the profile. |
| Publish: `ERROR_USER_NOT_AUTHORIZED_FOR_*` or access denied | Run `.\Repair-MopBossDev.ps1 -PublishUser <your Web Deploy account>`. |
| Publish: `ERROR_DESTINATION_NOT_REACHABLE` | Web Management Service stopped or port 8172 blocked from your PC. |
| Everyone gets 404 | Their address is not in `tester-ips.txt`. |
| API 500.34 (mixing hosting models), or no 404 for unknown visitors | `Repair-MopBossDev.ps1` has not run: `/api` is in the site's own pool and the access rules are missing. Run it. |
| Website 502.5 | `C:\MopBoss-Dev\logs\web\node_*.log` (usually `web.runtime.env` missing or unreadable). |
| API 500.30 or `-Verify` says not ready | Event Viewer > Application; `api.settings.json`; pending migrations. |
| Site offline after an interrupted publish | `app_offline.htm` left in the site folder or `api\`: publish again. |
| Anything else | Every run writes `C:\MopBoss-Dev\logs\repair-*.log`; IIS configuration backups are in `C:\MopBoss-Dev\backups`. |
