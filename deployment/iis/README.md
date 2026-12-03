# Mop Boss on IIS: development and production

One deployment architecture for both environments: Visual Studio Web Deploy profiles, a website build
on your PC, and one server setup script. Every value that differs between the environments is fixed in
`MopBoss.Environments.ps1` (scripts) and `MopBoss.Publish.targets` (publishing), and every script
refuses the other environment's site, folder, database and logins.

| | Development | Production |
| --- | --- | --- |
| Instruction | "Publish" / "Migrate" | "Publish prod" / "Migrate prod" (never implied) |
| Publish profile | `MopBoss-Dev` | `MopBoss-Prod` (needs `/p:MopBossConfirmProduction=MB-Prod`) |
| Site URL | https://dev.mopboss513.com | https://mopboss513.com (www redirects here) |
| IIS site | `dev.mopboss513` | `mopboss513` |
| Physical folder | `C:\inetpub\sites\dev.mopboss513` | `C:\inetpub\sites\mopboss513` |
| Server root (settings) | `C:\MopBoss-Dev` (`config\`) | `C:\MopBoss-Prod` (`config\`) |
| API pool / ASP.NET environment | `MopBoss-Dev-API` / `HostedDevelopment` | `MopBoss-Prod-API` / `Production` |
| Database | `MB-Dev` | `MB-Prod` |
| SQL logins (runtime / migration) | `mbdev_runtime` / `mbdev_migrator` | `mbprod_runtime` / `mbprod_migrator` |
| Loopback ports (API / website) | 5100 / 3100 | 5200 / 3200 |
| Search engines | `noindex` | indexable; HSTS (no `includeSubDomains`) |
| Email | test inbox override required | real recipients; override forbidden |

Each environment has its own settings file, runtime and migration credentials, Data Protection
certificate (`dataprotection.pfx`), site secret and SMTP key. None of them is ever published or
committed.

| File | Runs where | Purpose |
| --- | --- | --- |
| `../../MopBoss.Server/Properties/PublishProfiles/MopBoss-Dev.pubxml`, `MopBoss-Prod.pubxml` | Visual Studio | **Publish** the API and the website |
| `MopBoss.Publish.targets` | Visual Studio (imported by both profiles) | Banner, guards, server check, website deploy, history |
| `MopBoss.Environments.ps1` | both | The environment table used by every script |
| `Build-MopBossWeb.ps1 -Environment Dev\|Prod` | your PC (called by the profile) | Builds the Next.js website for that environment |
| `Repair-MopBoss.ps1 -Environment Dev\|Prod` | VPS, administrator | Repeatable server setup; `-Describe` (actual configuration), `-Verify` (running site) |
| `Invoke-MopBossServerMigration.ps1 -Environment Dev\|Prod` | VPS, administrator | **Migrate**: backup, then `database\Invoke-MopBossMigration.ps1` as the migration login |
| `templates\` | | Website `web.config` and start script (added to every website build) |

## Layout (per environment)

```
IIS site <site>   https://<host>   C:\inetpub\sites\<site>
  /       website (Next.js, node run by the ASP.NET Core Module)    pool MopBoss-<Env>
  /api    API (ASP.NET Core child application, <site folder>\api)    pool MopBoss-<Env>-API
  loopback bindings 127.0.0.1:<api port> and 127.0.0.1:<web port>: the server's own calls only
C:\MopBoss-<Env>
  config\  api.settings.json, web.runtime.env, dataprotection.pfx   (never published)
  data\    media\ (uploaded photos), web\ (website content snapshot)
  logs\    web\ (node output), repair-*.log, deployment-history.md (migrations)
  tools\   this commit's deployment scripts, copied by every publish
  backups\ IIS configuration copies made by Repair-MopBoss.ps1
```

Access rules live in IIS's own configuration for the site, not in any published file: HTTPS only,
only the environment's host names (others 404; production redirects www), `/health*` and
`/hooks/revalidate` hidden, `/media/*` served by the API.

## Publishing ("Publish" = development, "Publish prod" = production)

Visual Studio: **MopBoss.Server > Publish > MopBoss-Dev (or MopBoss-Prod) > Publish**. The Web Deploy
password is kept encrypted in the profile's `.pubxml.user` (git ignores it). The account must be a
server administrator: the server check uses the Web Deploy agent service.

1. **Banner (EXPECTED):** environment, operation, profile, IIS site and folder, settings folder,
   database and commit (with uncommitted files). The profile is refused if its site, `/api` app, Web
   Deploy host or URL is not its environment's. MopBoss-Prod also needs
   `/p:MopBossConfirmProduction=MB-Prod`.
2. **Server check (ACTUAL):** this commit's scripts are copied to `C:\MopBoss-<Env>\tools`, then
   `Repair-MopBoss.ps1 -Environment <Env> -Describe` runs on the server and prints the real IIS site
   and folders, the API pool's `ASPNETCORE_ENVIRONMENT`, the database named in the settings file,
   `DB_NAME()` over the runtime connection and the email test-inbox setting. Any mismatch stops the
   publish before anything is deployed.
3. The website is built for that environment (`artifacts\iis-dev\web` or `artifacts\iis-prod\web`)
   with an environment marker the profile checks. A production build containing the development
   address is refused. The API output is checked: no certificate, key, `secrets.json`, `.env`, local
   settings, or the other environment's `appsettings.*.json`.
4. Web Deploy copies the API to `<site>/api`, then the website to the site root, each with
   `app_offline.htm` while copying, and empties the website's page cache.
5. The outcome is recorded in `Documents\MopBoss Deployments\deployment-history.md` on your PC
   (outside the repository, never secrets).

Publishing never changes the database.

## Migrating ("Migrate" = development, "Migrate prod" = production)

On the VPS, elevated, from `C:\MopBoss-<Env>\tools\deployment\iis` (copied by the last publish):

```powershell
.\Invoke-MopBossServerMigration.ps1 -Environment Dev
.\Invoke-MopBossServerMigration.ps1 -Environment Prod -ConfirmProduction MB-Prod
```

It refuses if either of the environment's logins has a user in the other database, backs up the
database (`COPY_ONLY`, verified), enables the migration login with a one-time password nobody sees,
and runs `database\Invoke-MopBossMigration.ps1`. That script shows EXPECTED and ACTUAL (`DB_NAME()`,
server, login), lists the pending migrations, refuses unless `DB_NAME()` is exactly the environment's
database, and stops at the first error. Afterwards the migration login is disabled again, the runtime
login's permissions (`database\least-privilege.sql`) are re-applied, and the outcome is recorded in
`C:\MopBoss-<Env>\logs\deployment-history.md`.

Apply migrations **before** publishing a build that needs them.

## Server setup

On the VPS, in an **elevated Windows PowerShell**:

```powershell
.\Repair-MopBoss.ps1 -Environment Dev
.\Repair-MopBoss.ps1 -Environment Prod -ProvisionDatabase
.\Repair-MopBoss.ps1 -Environment Prod -Describe
.\Repair-MopBoss.ps1 -Environment Prod -Verify
```

It keeps everything already configured (settings, certificate, photos) and creates only what is
missing. With `-ProvisionDatabase` and no settings file yet, it creates the environment's runtime
login with a random password and its settings file. SMTP is configured separately (one-time encrypted
transfer, never typed into a command). It backs up the IIS configuration first.

## Local development (F5) and the Data Protection key ring

Local F5 currently uses the VPS MB-Dev database. Before around 2027-02-24, move local F5 to a local
database named `MB-Dev` (user secrets): from then on the hosted site creates Data Protection keys
encrypted with `dataprotection.pfx`, which local F5 cannot read. Do not delete keys.

## Troubleshooting

| Symptom | What to do |
| --- | --- |
| Publish: `RESULT MISMATCH` | The server is not configured as the profile's environment. Nothing was deployed; fix the server (`Repair-MopBoss.ps1 -Environment <Env>`), never the guard. |
| Publish: 401 / `ERROR_USER_UNAUTHORIZED` | Wrong user name or password in the profile. |
| Publish: `ERROR_DESTINATION_NOT_REACHABLE` | Web Management Service stopped or port 8172 blocked from your PC. |
| Website 502.5 | `C:\MopBoss-<Env>\logs\web\node_*.log` (usually `web.runtime.env` missing or unreadable). |
| API 500.30 or `-Verify` says not ready | Event Viewer > Application; `api.settings.json`; pending migrations. |
| Site offline after an interrupted publish | `app_offline.htm` left in the site folder or `api\`: publish again. |
| Anything else | Every run writes `C:\MopBoss-<Env>\logs\repair-*.log`; IIS configuration backups are in `C:\MopBoss-<Env>\backups`. |
