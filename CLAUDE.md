# Mop Boss: deployment rules for Claude

This repository is public. Never commit server addresses, account names, passwords, keys, tokens or
connection strings.

## Environments

| | DEVELOPMENT | PRODUCTION |
| --- | --- | --- |
| Publish profile | `MopBoss-Dev` | `MopBoss-Prod` |
| Database | `MB-Dev` | `MB-Prod` |
| Domain | dev.mopboss513.com | mopboss513.com (www redirects to it) |
| IIS site | `dev.mopboss513` | `mopboss513` |
| Physical directory | `C:\inetpub\sites\dev.mopboss513` | `C:\inetpub\sites\mopboss513` |
| Settings | `C:\MopBoss-Dev\config` | `C:\MopBoss-Prod\config` |
| ASP.NET environment | `HostedDevelopment` | `Production` |
| SQL logins (runtime / migration) | `mbdev_runtime` / `mbdev_migrator` | `mbprod_runtime` / `mbprod_migrator` |

Each environment has its own runtime credentials, migration credentials, configuration files, Data
Protection keys and SMTP credentials. The values are fixed in `deployment/iis/MopBoss.Environments.ps1`
and `deployment/iis/MopBoss.Publish.targets`; details in `deployment/iis/README.md`.

## Permanent operating rules

- "Publish" defaults to development.
- "Migrate" defaults to development.
- "Publish prod" explicitly authorizes production publishing.
- "Migrate prod" explicitly authorizes production migrations.
- "Push" means GitHub only and never triggers publishing.
- Publishing and migrations are separate operations.
- Never infer production authorization from a generic instruction.

Before every publish or migration, display the resolved environment, publish profile, IIS destination,
database name and operation being performed. The publish profiles and migration scripts print this as
an EXPECTED block, then the ACTUAL configuration read from the server; any mismatch stops them.

Separation is enforced in code and scripts, not only here:

- The API refuses to start against the other environment's database (`StartupValidation`) and the
  Command Center switches off if `DB_NAME()` is not its environment's database (`CommandCenterReadiness`).
- Migrations verify `DB_NAME()` before applying anything and abort unless it exactly matches.
- `MopBoss-Prod` refuses to run without `/p:MopBossConfirmProduction=MB-Prod`; migrating MB-Prod
  requires `-ConfirmProduction MB-Prod`.
- If a guard fails, stop and report. Never weaken or bypass a guard to make an operation succeed.

## How

- **Publish** (dev): publish `MopBoss-Dev`. **Publish prod**: publish `MopBoss-Prod` with
  `/p:MopBossConfirmProduction=MB-Prod`. Publishing never migrates.
- **Migrate** (dev) / **Migrate prod**: on the server, elevated, from the environment's
  `tools\deployment\iis` folder: `Invoke-MopBossServerMigration.ps1 -Environment Dev` or
  `-Environment Prod -ConfirmProduction MB-Prod`. It backs up the database first. Never run
  `dotnet ef database update` against a hosted database.
- Never apply EF Core migrations locally against hosted databases; the user applies local migrations.

## Deployment history

Kept outside this repository and never containing secrets: environment, commit SHA, timestamp,
migrations applied and outcome.

- Publishing: `Documents\MopBoss Deployments\deployment-history.md` on the publishing PC.
- Migrations: `C:\MopBoss-<Env>\logs\deployment-history.md` on the server.
