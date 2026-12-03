# Mop Boss hosted development deployment (dev.mopboss513.com)

Everything needed to deploy the Mop Boss API and website to IIS on the Windows VPS as the
**hosted development** site, from one exact, CI-verified commit, with GitHub approval, and without
GitHub ever connecting to the server.

| File | Runs where | Purpose |
| --- | --- | --- |
| `../../.github/workflows/deploy-dev.yml` | GitHub-hosted runners | Verify commit, build, attest, record the approved deployment, wait for the server's result |
| `Publish-MopBossDev.ps1` | runner / developer PC | Build the bundle (API + standalone website) from one commit |
| `Update-MopBossDev.ps1` | VPS, scheduled task | Pull, verify and deploy the approved deployment (`-Watch`), or a bundle file |
| `Restore-MopBossDev.ps1` | VPS, administrator | Authorised rollback to a release kept on the server |
| `Test-MopBossDev.ps1` | VPS, anyone with read access | Health, access-guard and safety check (read-only) |
| `Install-MopBossDev.ps1` | VPS, administrator | One-time, repeatable setup, step by step |
| `MopBossDev.psm1` | (module) | Shared functions; Windows PowerShell 5.1, ASCII only |
| `templates\` | | IIS proxy `web.config`, API settings, website runtime settings, WinSW service, scheduled task, `app_offline.htm` |
| `../../MopBoss.Server/Properties/PublishProfiles/MopBoss-Dev.pubxml` | Visual Studio | Release, win-x64, framework-dependent folder publish (no credentials) |

---

## 1. How a deployment works

```
 You (GitHub, Actions tab)            GitHub-hosted runners                   VPS (outbound HTTPS only)
 ───────────────────────────          ─────────────────────────────           ─────────────────────────────────────
 Run "Deploy development" ──────────▶ verify: SHA, branch, CI passed,
   commit = full SHA                   not a downgrade
   mode = forward | rollback          build (windows): API + website from
                                       that commit -> bundle + SHA-256
                                      attest: signed build provenance
 Approve "development" ◀───────────── deploy job waits for approval
                                      creates GitHub deployment (queued)  ◀── agent polls every 2 minutes
                                                                              checks deployment, run, artifact
                                                                              downloads bundle, checks SHA-256
                                                                              gh attestation verify (provenance)
                                                                              manifest = approved commit/run/mode
                                                                              access guard, order, schema check
                                                                              switch, refresh content, health
                                      ◀──────────────── status: success/failure (automatic rollback on failure)
 Run shows the result
```

* **Pull model.** Nothing listens for GitHub on the server; no inbound port is opened; there is
  **no self-hosted runner**. The agent is a scheduled task that asks GitHub for approved
  deployments, using a fine-grained token that can only read Actions artifacts and read/write
  deployment statuses of this one repository.
* **One exact commit, CI verified.** The workflow takes a full 40-character SHA, checks that it is on
  an allowed branch (default `main`; variable `DEV_DEPLOY_BRANCHES`), and that the latest completed
  `ci.yml` run for exactly that SHA in this repository succeeded. The API and the website are built
  from that one checkout in one job; the bundle records the SHA, and the live API's version must
  contain it.
* **Approval.** The `deploy` job uses the GitHub environment `development` with you as required
  reviewer. Nothing reaches the server until you approve.
* **Provenance.** `actions/attest-build-provenance` signs the bundle. The server runs
  `gh attestation verify --signer-workflow .../deploy-dev.yml --source-ref refs/heads/main
  --deny-self-hosted-runners`, so only bundles built by this workflow, from `main`, on GitHub's own
  runners are accepted. The bundle's `manifest.json` must name the approved commit, run, mode and
  release, and every file must match `checksums.sha256`.
* **No replays, no accidental downgrades.** Each GitHub deployment is processed once
  (`state\agent\processed-deployments.txt`); deployments older than 120 minutes are refused as
  stale; older waiting deployments are marked superseded. A forward release must be later on the
  branch (`sequence` = first-parent commit count) and built by a later workflow run than the live
  one. Going back is only possible as an **explicit rollback**: a workflow run with `mode=rollback`
  and a reason (recorded in the attested manifest), or `Restore-MopBossDev.ps1` by an administrator.
* **Database.** Migrations are **never** applied by any of this. Before traffic moves, the new build
  runs `MopBoss.Server.dll check-schema` against MB-Dev; it must match the build's migrations
  exactly or nothing is switched. Apply migrations yourself first, as always.
* **Health and rollback.** After the switch: signed content refresh, then API liveness/readiness,
  exact build version, website build id, a static asset, image optimisation, key pages, the `/quote`
  redirect, `robots.txt`, and that an unsigned refresh request is refused. If anything fails, the
  previous release is put back automatically (after its own schema check) and the run fails.
* **One at a time.** GitHub: `concurrency: deploy-development`. Server: an exclusive lock
  (`state\deploy.lock`, released by Windows even if the process dies) and the task's
  `IgnoreNew` policy. An interrupted switch leaves `state\in-progress.json`; `Test-MopBossDev.ps1`
  reports it and the next deployment or restore replaces both folders completely.
* **Fail closed.** The agent refuses to deploy unless the proxy `web.config` has the tester
  allowlist (`allowUnlisted="false"`, at least one address, no all-addresses entry) and
  `X-Robots-Tag: noindex`. If IIS cannot apply the allowlist (feature missing or section locked) it
  answers 500.19 to everyone instead of serving the site.
* **Every wait is bounded** (seconds, overridable in `config\deploy.psd1`): health after a switch
  shares one 180 s budget (content refresh included); schema check 180; provenance check 180; each
  GitHub call 60; artifact download 600; service stop/start 60; API file release 90. The scheduled
  task stops after 35 minutes; the workflow waits 40 minutes for the server's answer; the jobs have
  10/45/10/45-minute limits.

## 2. Security model

### Identities

| Identity | What it is | Can | Cannot |
| --- | --- | --- | --- |
| `IIS AppPool\MopBoss-Dev-API` | API application pool (virtual) | read `api\`; read `config\api.settings.json` and `config\dataprotection.pfx`; modify `data\media` | write program files, touch other sites |
| `NT SERVICE\MopBoss-Dev-Web` | website service account (virtual) | read `web\` and `service\`; modify `data\web`, `logs\web` | write program files, read API settings |
| `mopboss-deploy` | local user for the scheduled task, **not an administrator**, no interactive or RDP logon | modify `api\ web\ releases\ incoming\ state\ logs\deploy`; read/run `deploy\`; read `api.settings.json`, `dataprotection.pfx`, the proxy `web.config`, its own token file; start/stop/query **only** the `MopBoss-Dev-Web` service | change IIS configuration, other sites, other services, the scripts it runs, the proxy `web.config`, firewall, certificates, any database login |
| Administrators | you | everything; run `Install-` and `Restore-` | |

* **Deployment rights are separate from runtime rights.** The running API and website cannot
  modify their own code; the deploy account cannot change IIS, the proxy, the service definition or
  the scripts it runs. It reads the API settings and Data Protection certificate only because it
  runs the new build's schema check with the same settings (the right to deploy code to the API
  already implies access to what that code can read).
* **Privileged operations are delegated narrowly instead of granting admin rights:**
  * *Restarting the API* needs no IIS rights: the agent writes `app_offline.htm` into `api\`
    (the ASP.NET Core Module stops the app and serves the page), replaces the files and removes it.
  * *Restarting the website* uses one access-control entry on the `MopBoss-Dev-Web` service
    (`sc sdset`, rights `CC LC LO RP WP RC`: query, start, stop, read; not change or delete),
    added by `Install -Step WebService`.
  * *Everything else* (sites, pools, bindings, certificates, firewall, the proxy `web.config`,
    the scheduled task) changes only when an administrator runs `Install-MopBossDev.ps1`.
* **Credentials stay outside packages.** Bundles carry no settings with secrets, no `.env`, no
  certificates (the publish script refuses them). Server secrets live in `C:\MopBoss-Dev\config`
  (administrators + the identities above, per file). The GitHub token is stored with DPAPI
  (machine scope) in a file only administrators, SYSTEM and the deploy account can read; scripts
  never print it and redact it from errors. GitHub holds no server, SQL or SMTP credential.
* **Token permissions (narrowest possible).** Workflow: `permissions: {}` at the top; `verify`
  reads contents, actions and deployments; `build` reads contents; `attest` adds `id-token: write`
  and `attestations: write`; `deploy` only `deployments: write`. Actions are pinned to verified
  commit SHAs. No secrets are used and `pull_request` can never run this workflow.
* **SQL.** The site uses the existing least-privilege runtime login (`mbdev_runtime`); never
  `sa` or a sysadmin login, and never from GitHub.

## 3. Server layout

```
C:\MopBoss-Dev\
  api\         live API (IIS site MopBoss-Dev-API, http://127.0.0.1:5100)
  web\         live website (service MopBoss-Dev-Web, http://127.0.0.1:3100)
  releases\    unpacked, verified releases (last 5 kept, plus live and previous)
  incoming\    downloads in progress
  state\       current.json, history.jsonl, deploy.lock, in-progress.json, agent\ (token, processed list)
  config\      deploy.psd1 (optional), api.settings.json, web.runtime.env, dataprotection.pfx, tester-ips.txt
  data\media\  uploaded photos      data\web\  website content snapshot
  service\     WinSW + generated service definition
  deploy\      copy of these scripts (read-only for the deploy account)
  logs\deploy\ one log per deployment, agent-errors.log    logs\web\  website output
  backups\proxy\ previous proxy web.config files
```

Public traffic: `https://dev.mopboss513.com` -> IIS site `dev.mopboss513`
(`C:\inetpub\sites\dev.mopboss513`, pool `MopBoss-Dev`) -> `/api/*` and `/media/*` to `127.0.0.1:5100`,
everything else to `127.0.0.1:3100`. `/health*` and `/hooks/revalidate` are not public. Ports 5100
and 3100 listen on loopback only and must not be opened in the firewall.

## 4. VPS setup (once)

Run everything in an **elevated Windows PowerShell 5.1** window. Copy this folder to the server
first (for example `C:\MopBoss-Setup\iis-dev`) and `cd` into it. `.\Install-MopBossDev.ps1` with no
step is a read-only preflight; run it whenever you like.

### 4.1 Prerequisites

1. IIS features (Server Manager or):
   ```powershell
   Install-WindowsFeature Web-Server, Web-IP-Security, Web-AppInit, Web-Mgmt-Console
   ```
2. **URL Rewrite 2.1** and **Application Request Routing 3.0** (Microsoft downloads, MSI).
3. **.NET 10 Hosting Bundle** (ASP.NET Core Runtime 10.0.x, Windows Hosting Bundle). Then `iisreset`.
4. **Node.js 22 LTS** x64 MSI to `C:\Program Files\nodejs`.
5. **GitHub CLI** MSI to `C:\Program Files\GitHub CLI` (only used for `gh attestation verify`).
6. **WinSW v2.14.2** `WinSW-x64.exe` from
   `https://github.com/winsw/winsw/releases/download/v2.14.2/WinSW-x64.exe`. SHA-256 must be
   `77bc980a0ad882ada588d7682ad4281fcdf4a540e6dd599e35d3a28d1f622448` (the install step checks it).
7. `.\Install-MopBossDev.ps1` — preflight should now pass apart from the items below.

### 4.2 Deploy account

```powershell
$pw = Read-Host -AsSecureString 'Password for mopboss-deploy (long, random; store it in your password manager)'
New-LocalUser -Name mopboss-deploy -Password $pw -PasswordNeverExpires -UserMayNotChangePassword -Description 'Mop Boss dev deploy agent (no admin)'
```
Do **not** add it to any group. In *Local Security Policy -> User Rights Assignment*, add
`mopboss-deploy` to **Deny log on locally** and **Deny log on through Remote Desktop Services**.
(Task Scheduler gives it *Log on as a batch job* when the task is registered.)

### 4.3 Folders, settings and certificates

```powershell
.\Install-MopBossDev.ps1 -Step Folders
.\Install-MopBossDev.ps1 -Step Settings
```
`Settings` creates (never overwrites):
* `config\api.settings.json` from the template with a generated site secret, and the Data Protection
  certificate `config\dataprotection.pfx` (self-signed, RSA 3072, 10 years, random password stored
  in the settings file). **Edit `api.settings.json`**: SQL server, `mbdev_runtime` password,
  optionally SMTP (with `DevelopmentRecipientOverride`, which is required whenever SMTP is set).
* `config\web.runtime.env` with the same site secret.
* `config\tester-ips.txt` (see section 7).

**Back up `dataprotection.pfx` and `api.settings.json`** (they hold the certificate and its
password) to your password manager or an encrypted offline store. Losing the certificate after new
keys have been created with it signs everyone out and voids open set-up/reset links (accounts,
passwords and MFA are not lost).

HTTPS certificate for `dev.mopboss513.com`: keep whatever the existing `dev.mopboss513` site uses
(for example win-acme / Let's Encrypt with automatic renewal). Preflight shows its expiry.

### 4.4 API site, reverse proxy, website service, agent

```powershell
.\Install-MopBossDev.ps1 -Step ApiSite
.\Install-MopBossDev.ps1 -Step Proxy -EnableArrProxy      # -EnableArrProxy only the first time, if ARR proxy is off
.\Install-MopBossDev.ps1 -Step WebService -WinSWPath C:\path\WinSW-x64.exe
.\Install-MopBossDev.ps1 -Step Agent                       # asks for the mopboss-deploy password (stored by Task Scheduler)
.\Install-MopBossDev.ps1 -Step Token                       # asks for the GitHub token (section 5.2)
```
* `ApiSite`: pool `MopBoss-Dev-API` (no managed code, always running, `ASPNETCORE_ENVIRONMENT=HostedDevelopment`,
  `MOPBOSS_SETTINGS_FILE`), site `MopBoss-Dev-API` bound to `127.0.0.1:5100` only.
* `Proxy`: renders the proxy `web.config` from the template and `tester-ips.txt`, checks it with the
  access guard **before** writing it, backs up the old one, and unlocks `ipSecurity` and two rewrite
  server variables **for this site only**. ARR's proxy switch is server-wide but only affects sites
  that have proxy rules.
* `WebService`: WinSW service `MopBoss-Dev-Web` as `NT SERVICE\MopBoss-Dev-Web`, delayed auto-start,
  restarts on failure, and the deploy account's start/stop right on this service only.
* `Agent`: copies the scripts to `C:\MopBoss-Dev\deploy` and registers
  `\MopBoss\MopBoss-Dev-Deploy-Agent` (every 2 minutes, least privilege, 35-minute limit).

Then `.\Install-MopBossDev.ps1` (preflight) and, after the first deployment, `C:\MopBoss-Dev\deploy\Test-MopBossDev.ps1 -Public`.

To change server settings later (ports, time limits), create `C:\MopBoss-Dev\config\deploy.psd1`,
for example `@{ HealthTimeoutSeconds = 240 }`; unknown keys are refused.

## 5. GitHub setup (once)

The workflow can only be started once `deploy-dev.yml` is on the default branch (`main`), and it
refuses to run from any other branch.

### 5.1 Environment and branch protection

*Settings -> Environments -> New environment* `development`:
* **Required reviewers**: you. (Leave *Prevent self-review* off while you are the only maintainer.)
* **Deployment branches and tags**: *Selected branches* -> `main`.
* No environment secrets are needed.

Recommended: *Settings -> Branches* -> protect `main` (pull request required, `ci.yml` checks
required, no force push). The repository is public, so environments with required reviewers and
artifact attestations are available on the free plan.

Optional variable `DEV_DEPLOY_BRANCHES` (space-separated) to allow commits from more branches than `main`.

### 5.2 The agent's token

*Settings (your account) -> Developer settings -> Fine-grained tokens -> Generate*:
* Resource owner: your account; **Only select repositories**: `campbellscode/MopBoss`.
* Repository permissions: **Actions: Read-only**, **Deployments: Read and write**,
  **Attestations: Read-only** (if listed), **Metadata: Read-only** (automatic). Nothing else.
* Expiration: 90 days. Put a reminder in your calendar.

Store it on the server with `.\Install-MopBossDev.ps1 -Step Token` (hidden input; it checks the
token works). To rotate: create the new token, run `-Step Token` again, delete the old token.

## 6. Deploying

### First and every later deployment

1. Merge to `main`; wait for **CI** to pass on that commit. Apply any new EF migrations to MB-Dev
   yourself (the deployment refuses a schema mismatch and never migrates).
2. *Actions -> Deploy development -> Run workflow* (branch `main`): `commit` = the full SHA,
   `source_branch` = `main`, `mode` = `forward`.
3. When the run pauses at **deploy**, review and **Approve**.
4. Within about 2 minutes the server picks it up; the run shows *queued -> in_progress -> success*
   (or *failure* with the reason, after an automatic rollback). Logs on the server:
   `C:\MopBoss-Dev\logs\deploy`.

### Rollback

* **Through GitHub (preferred, attested):** run the workflow with the older commit, `mode=rollback`
  and a reason. It still needs CI success for that commit and your approval.
* **On the server (release still kept there):**
  ```powershell
  C:\MopBoss-Dev\deploy\Restore-MopBossDev.ps1 -List
  C:\MopBoss-Dev\deploy\Restore-MopBossDev.ps1 -Reason "Contact form broken in 91-abc1234"          # back to the previous release
  C:\MopBoss-Dev\deploy\Restore-MopBossDev.ps1 -Release 88-1a2b3c4-r123456 -Reason "..."            # a specific one
  ```
  Asks for confirmation; the schema must match that older release (migrations are never reversed).

### Manual bundle (exceptional)

`Publish-MopBossDev.ps1 -Commit <sha>` on your PC builds `artifacts\iis-dev\mopboss-dev-*.zip`. On
the server: `Update-MopBossDev.ps1 -BundlePath <zip> -AllowUnattested` (administrator). Without a
workflow run there is no provenance; use only for bundles you built yourself.

### Visual Studio

*Publish -> MopBoss-Dev* produces the API folder (`bin\publish\MopBoss-Dev`, Release, win-x64,
framework-dependent). It is for inspection; deployments go through the workflow so the API and the
website always come from the same verified commit.

## 7. Who can reach the site

### Updating tester addresses (safe procedure)

1. Ask the tester for their public IPv4 address (for example from `https://ifconfig.me`).
2. On the server edit `C:\MopBoss-Dev\config\tester-ips.txt`: one entry per line, `203.0.113.7` or a
   network `203.0.113.0 255.255.255.0`; `#` comments allowed. Remove people who no longer test.
3. `.\Install-MopBossDev.ps1 -Step Proxy` — it validates every line, refuses an empty list or an
   all-addresses entry, checks the rendered file with the access guard, keeps a backup in
   `backups\proxy`, and only then replaces `web.config` (IIS picks it up without a restart).
4. `C:\MopBoss-Dev\deploy\Test-MopBossDev.ps1 -Public` and ask the tester to open the site.
   Everyone else gets **404**. Home connections change addresses now and then; repeat when they do.

Every response carries `X-Robots-Tag: noindex, nofollow, noarchive`, `robots.txt` disallows
everything, and the website adds the same header itself outside production.

### Optional, later: VPN or identity gateway

An IP allowlist is simple but tied to changing home addresses. Two sound upgrades, neither needed now:
* **Private network (Tailscale or WireGuard):** testers join a private network; IIS binds or allows
  only the VPN range; nothing is public. Strongest; testers install an app.
* **Identity-aware proxy (for example Cloudflare Access with Cloudflare Tunnel):** the site is
  reachable only after signing in with an allowed email; the tunnel is outbound-only, so the
  server's HTTPS port need not be public at all. Keep the allowlist as a second layer until it works.

## 8. Local development isolation (F5) and the Data Protection key ring

**Today** local F5 (`Development`, user secrets) uses the VPS MB-Dev database. Once the hosted site
runs, MB-Dev must be used by the hosted site only. Do this **before the first hosted deployment**,
when you choose to; nothing here has been changed for you:

1. Create a local SQL Server database named `MB-Dev` (SQL Server Developer/Express, or a container
   such as `mcr.microsoft.com/mssql/server:2022-latest` on a local port). The `Development` guard
   requires that name; it is a different server, so there is no clash.
2. Apply the migrations to it yourself (`database/Invoke-MopBossMigration.ps1` or
   `database/MopBoss.migrations.idempotent.sql`, against the local server only), and create a
   least-privilege login with `database/least-privilege.sql`.
3. Point user secrets at it: `dotnet user-secrets set "ConnectionStrings:MopBoss" "<local connection>"`
   in `MopBoss.Server`. Provision a local admin with
   `dotnet run -- provision-admin --role SuperAdmin --email you@example.com --print-link`.
4. Leave the VPS administrator accounts and the MB-Dev key ring as they are.

**Why this matters for the key ring.** Admin sign-in cookies, set-up links and MFA cookies are
protected with ASP.NET Core Data Protection keys stored in MB-Dev (`DataProtectionKeys`). MB-Dev
holds one key today, created by local F5 without certificate protection (activated 2026-11-28,
expires 2027-02-26).
* The hosted site (`HostedDevelopment`) requires a certificate (`DataProtection:CertificatePath`).
  It **reads the existing unprotected key normally**: no one is signed out, no account changes.
* New keys are created by the hosted site about two days before the current one expires
  (around 2027-02-24), and those are **encrypted with the certificate**.
* Local F5 has no certificate. If it still used MB-Dev then, it could not read the new keys (its
  sessions and links would fail) and it might create unprotected keys of its own. Hence step 1-3.
* Do **not** delete keys. Removing a key invalidates every cookie and link it protected.
* Optional, only if you want certificate-protected keys at once: revoke the current key so the
  hosted site creates a protected one. Everyone is signed out once (accounts, passwords and MFA
  remain). Not necessary.

## 9. Troubleshooting

| Symptom | Where to look / what to do |
| --- | --- |
| Run stays *queued* | Task `\MopBoss\MopBoss-Dev-Deploy-Agent` running? `logs\deploy\agent-errors.log` (token expired, network). Deployments older than 120 min are refused: run again. |
| "Provenance could not be verified" | Run started from a branch other than `main`, a self-hosted runner, or a bundle not from this workflow. |
| "not newer than the live commit" | Use `mode=rollback` with a reason, or `Restore-MopBossDev.ps1`. |
| "database is not compatible" | Apply the pending migration(s) to MB-Dev yourself, then run the workflow again. |
| "not restricted to testers" | `tester-ips.txt` empty or proxy `web.config` edited by hand: run `-Step Proxy`. |
| Everyone gets 500.19 | IP and Domain Restrictions feature missing or `ipSecurity` locked: install `Web-IP-Security`, run `-Step Proxy`. |
| "A switch ... never finished" | Power loss or killed process: run the workflow again or `Restore-MopBossDev.ps1`; both replace both folders completely. |
| Website down | `Get-Service MopBoss-Dev-Web`, `C:\MopBoss-Dev\logs\web`. |
| API down | Event Viewer -> Application (IIS AspNetCore Module V2), `api\app_offline.htm` left behind?, `Test-MopBossDev.ps1`. |

## 10. Manual configuration checklist

- [ ] IIS features: Web-Server, IP and Domain Restrictions, Application Initialization
- [ ] URL Rewrite 2.1, ARR 3.0, .NET 10 Hosting Bundle (+ `iisreset`), Node.js 22 LTS, GitHub CLI, WinSW v2.14.2 (hash checked)
- [ ] Local user `mopboss-deploy`: not admin, deny local and RDP logon, password in your password manager
- [ ] `-Step Folders`, `-Step Settings`; SQL/SMTP filled in `api.settings.json`; PFX + settings backed up
- [ ] HTTPS certificate on `dev.mopboss513` valid and auto-renewing
- [ ] `tester-ips.txt` filled; `-Step ApiSite`, `-Step Proxy`, `-Step WebService`, `-Step Agent`, `-Step Token`
- [ ] Firewall: only 80/443 (and your admin access) open; 5100/3100 **not** open
- [ ] GitHub: environment `development` (required reviewer, branch `main`); branch protection on `main`; token created (90 days, calendar reminder)
- [ ] Local F5 moved off the VPS MB-Dev (section 8) before the first hosted deployment
- [ ] `deploy-dev.yml` merged to `main`; first run approved; `Test-MopBossDev.ps1 -Public` passes

## 11. How this was tested

Without access to the VPS, the scripts were run under Windows PowerShell 5.1 against an isolated
copy of the layout (`HostMode = 'Process'` in `deploy.psd1`: the API and website run as plain
processes instead of IIS and the service; test-only, never written by the installer), a throwaway
SQL Server container, a local SMTP sink and a local HTTPS proxy reproducing the IIS rules, with real
bundles built by `Publish-MopBossDev.ps1`. Covered: first, forward, repair and recovery deployments;
refusal of unattested, tampered, out-of-order and schema-mismatched bundles and of a missing
allowlist; the lock against concurrent runs; automatic rollback of a broken release; an interrupted
switch and its recovery; explicit restore; restarts; validator rules for GitHub deployments,
manifests, order and the access guard; and in a browser through the HTTPS proxy: pages, static
assets, image optimisation, the contact form and its email, sign-in with MFA, the MFA QR code,
content editing, preview, publishing with immediate refresh, photo upload and serving, and staying
signed in across restarts. The IIS-only paths (`app_offline.htm`, service control, installer steps)
and the GitHub agent path (`-Watch`) need the first real run on the server to be proven.
