# Deployment (IIS, self-contained)

Three PowerShell scripts + one config file deploy and maintain the IT Knowledge Base on a Windows/IIS server. The app is published **self-contained** for `win-x64`, so the server needs only IIS and the ASP.NET Core Hosting Bundle's IIS module (`AspNetCoreModuleV2`) — no .NET runtime install.

## Files

| File | Runs where | Purpose |
|------|-----------|---------|
| `build-package.ps1` | build machine (needs .NET SDK) | `dotnet publish` self-contained, then zip the app files + `deploy/` + `package.manifest.json` |
| `install.ps1` | server (Administrator) | Configure the extracted folder in place: app pool, site, HTTP/HTTPS bindings, self-signed cert, permissions |
| `update.ps1` | server (Administrator) | Compare versions, deploy a newer (or `-Reinstall` same) package behind an Updating page, restart, fail if the site doesn't answer; then registers the update helper |
| `update-helper.ps1` | server (scheduled task, SYSTEM) | Carries out updates and rollbacks requested from Account & settings → Update; rolls back by itself when an update breaks the site |
| `site-health.ps1` | server (dot-sourced) | The "is the site serving?" probe `update.ps1` and `update-helper.ps1` share: it probes the site's real IIS bindings, not the ports in `deploy.config.json` |
| `restore-on-server.ps1` | server (elevated) | Restores a backup zip without the browser: stops the app pool, keeps a copy of `App_Data`, replaces `kb.db` + `uploads`, starts the pool |
| `register-helper.ps1` | server (Administrator) | Schedules `update-helper.ps1` every minute as SYSTEM and denies the app pool write access to `deploy\`; called by `install.ps1` and `update.ps1` |
| `deploy.config.json` | — | All configurable values; edit directly or via `install.ps1 -Interactive` |

## Package layout

```
ITKnowledgeBase-<version>-win-x64.zip
├── <published app files>    including web.config
├── deploy/                  install.ps1, update.ps1, update-helper.ps1, register-helper.ps1, site-health.ps1, restore-on-server.ps1, deploy.config.json
└── package.manifest.json    product / version / runtime / built
```

## Building a release package

There is **one** way to cut a release: push a version tag. The `Release` GitHub
Action ([`.github/workflows/release.yml`](../.github/workflows/release.yml)) then
builds the self-contained package and attaches it to the GitHub Release for that tag.

```bash
git tag -a v1.8 -m "v1.8 — ..."
git push origin v1.8          # the Action builds ITKnowledgeBase-1.8-win-x64.zip and publishes the release
```

Do **not** also run `gh release create` by hand — the workflow is idempotent (if a
release for the tag already exists it just attaches the zip), so the tag push is all
that's needed. To build a package locally without releasing, run `build-package.ps1`
(below) or trigger the workflow manually (`workflow_dispatch`), which uploads the zip
as a build artifact only.

The zip is extracted **into the folder the site is served from** (e.g. `C:\inetpub\KnowledgeBase`), so the app files land at the site root. Nothing is copied at install time, and the site's physical path is simply the folder that holds `deploy\` — it is not configurable.

## First deploy

```powershell
# On the build machine:
.\deploy\build-package.ps1              # -> artifacts\ITKnowledgeBase-<ver>-win-x64.zip

# On the server (elevated), extract the zip into the site folder and install in place:
Expand-Archive .\ITKnowledgeBase-<ver>-win-x64.zip -DestinationPath C:\inetpub\KnowledgeBase -Force
C:\inetpub\KnowledgeBase\deploy\install.ps1 -Interactive   # prompts for each value, writes them back to deploy.config.json
```

`install.ps1` creates `App_Data\uploads`, grants the app pool identity write access to `App_Data`, creates the site/pool/bindings, and creates (or reuses) a self-signed cert for `Https.CertSubject`.

## Updating

Drop a new package zip in the **update path** and run:

```powershell
.\update.ps1                            # newest zip in the update path; installs only if newer
.\update.ps1 -Reinstall                 # redeploy the same version
.\update.ps1 -PackageZip C:\dist\ITKnowledgeBase-1.8.0-win-x64.zip
.\update.ps1 -Force                     # allow downgrade
```

`update.ps1` puts up an **Updating** page (`app_offline.htm`, which also makes the ASP.NET Core module release the app's files; the app pool is stopped only if they are still locked after 30 s), replaces app files **preserving `App_Data`, `appsettings.Production.json`, `logs`, and `deploy\` (so the resolved `deploy.config.json` survives; every `deploy\*.ps1` is refreshed from the package)**, takes the page down, and polls the site — **throwing if it doesn't answer within 120 s**. The probe (`site-health.ps1`) reads the site's bindings from IIS and tries each one on this machine; with `curl.exe` (built into Server 2019+) an HTTPS host-name binding is pinned to the local address, so neither DNS nor a proxy is involved. Any answer below 500 counts as up. It does not trust `Http`/`Https` in `deploy.config.json`, which go stale when a binding is changed by hand. EF migrations are additive and applied by the app on startup — the restart is the migration step. Last, it runs `register-helper.ps1`.

### Updating from the browser (Account & settings → Update)

Admins can update without logging on to the server: **Update → Upload local file** (a release zip, within the app's upload limit) or **From GitHub** (paste a token each time — never stored — and pick a release; the server downloads it and checks GitHub's SHA-256). The app cannot replace its own files, so it only prepares, under `App_Data\update\`:

| File | Written by | Holds |
|------|-----------|-------|
| `packages\ITKnowledgeBase-x.y-win-x64.zip`, `staged.json` | app | the checked package waiting for the confirm |
| `backups\pre-update-*.zip`, `pre-rollback-*.zip` | app | backup taken before each request (last 3 kept, plus the one a rollback needs) |
| `request.json` | app | what to do: `update` or `rollback` |
| `helper.json` | helper | heartbeat each minute; the card refuses to queue work if it is older than 3 min |
| `status.json`, `last-run.log` | helper | outcome (`running` / `succeeded` / `failed` / `rolled-back`) and the run's transcript |

`update-helper.ps1` (scheduled task **ITKnowledgeBase Update Helper (&lt;site&gt;)**, every minute, SYSTEM) picks the request up, snapshots the current app files to `deploy\rollback\incoming`, runs `update.ps1 -PackageZip … -KeepOfflineOnFailure`, and checks the new version answers. If `update.ps1` fails after touching the site, or the site doesn't come back, it restores the snapshot and the pre-update backup (`rolled-back`); a refusal before anything changed is just `failed`. On success the snapshot becomes `deploy\rollback\app`, which **Roll back to x.y** restores together with the pre-update backup (today's data is backed up first). The app reports each outcome to the activity log and emails admins.

**First time:** after installing a release that contains these scripts the usual way, run `.\update.ps1 -Reinstall` once — the new `update.ps1` copies the helper scripts into `deploy\` and registers the task. From then on, every update is the button.

**If the card still says the helper isn't set up** (no task in Task Scheduler after the `-Reinstall`), register it directly from an elevated PowerShell. It reads the site and app pool names from `deploy.config.json` and lists the task afterwards:

```powershell
$c = Get-Content C:\inetpub\KnowledgeBase\deploy\deploy.config.json | ConvertFrom-Json; powershell -ExecutionPolicy Bypass -File C:\inetpub\KnowledgeBase\deploy\register-helper.ps1 -SiteName $c.SiteName -AppPoolName $c.AppPoolName; Get-ScheduledTask -TaskName 'ITKnowledgeBase*' | Select TaskName, State
```

Use the site root of another server in place of `C:\inetpub\KnowledgeBase`. The warning clears within a minute, once the task has run and written `helper.json`.

The helper runs with full rights on requests the app writes, so `register-helper.ps1` denies the app pool identity write access to `deploy\`: the app can ask for an update but never change the scripts that run it. It only accepts package and backup paths inside `App_Data\update`.

**If an update fails with "Site did not respond within 120s" or "did not respond after putting the previous version back"** while the site is actually up, the probe could not reach it. Up to 2.9.2 it probed `http://localhost:<Http.Port>/` whenever `deploy.config.json` had `Http.Enabled`, even on an HTTPS-only site (production has only `https *:443:kb.example.com`), and its HTTPS fallback could never pass on Windows PowerShell. From 2.9.3 the probe reads the IIS bindings. The helper runs the scripts already in `deploy\`, so the first update *to* 2.9.3 still uses the old probe: pick 2.9.3 on the card; when it asks "Install now", leave the dialog open, copy the downloaded package's scripts into `deploy\` from an elevated PowerShell, then click Install now:

```powershell
$z = Get-ChildItem C:\inetpub\KnowledgeBase\App_Data\update\packages\*.zip | Sort-Object LastWriteTime | Select-Object -Last 1; Add-Type -AssemblyName System.IO.Compression.FileSystem; $a = [IO.Compression.ZipFile]::OpenRead($z.FullName); $a.Entries | Where-Object { $_.FullName -like 'deploy/*.ps1' } | ForEach-Object { [IO.Compression.ZipFileExtensions]::ExtractToFile($_, (Join-Path C:\inetpub\KnowledgeBase\deploy $_.Name), $true); $_.Name }; $a.Dispose()
```

**Update path resolution** (first match wins): `-UpdatePath` on the command line, then `App_Data\update-path.txt` (mirrored from the admin-only **Update path** field on the app's Account & settings page — the GUI is the source of truth once an admin has saved it there), then `deploy.config.json` → `UpdatePath`, then `<site root>\dist`. A relative value from either source is resolved against the site root.

## Restoring a backup on the server

**Account & settings → Restore from backup** takes a backup zip of up to 4 GB. `web.config` raises IIS request filtering for the whole site to that size and the app keeps every other upload to 200 MB. Never give one path its own `<location path="api/...">` block in `web.config`: on IIS that path loses the app's handler and every request to it answers **404.0** (Win32 error 2) from the static-file handler. That is what broke browser restores in 2.9 – 2.9.3 (`404 0 2` in the IIS log, about 18 KB received); 2.9.4 fixes it.

When the browser cannot do it, restore the same zip on the server from an elevated PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File C:\inetpub\KnowledgeBase\deploy\restore-on-server.ps1 -Zip C:\path\to\kb-backup.zip
```

It checks the zip, stops the app pool, copies the current `kb.db` and `uploads` to `<site root>\App_Data-before-restore-<time>`, puts the zip's in their place and starts the pool. Delete that copy once the site checks out. The app adds the restored content to the search-by-meaning index when it starts.

## When IIS does not match the config

Both scripts stop and ask instead of guessing; each prompt has a default, and every list includes an abort that changes nothing. Without a console (scheduled task, `-NonInteractive`) they throw the question rather than hang.

`install.ps1`:

- **Site name already exists** — reuse it (repoint physical path, app pool and bindings), install under a different name, delete and recreate the site, or abort.
- **App pool already serves other sites** — share it (those sites recycle on every update here), create a separate pool under a different name, or abort.

`update.ps1`:

- **Configured site not found** — use the site that already serves this folder when there is exactly one, pick from a numbered list of the server's sites, or abort.
- **Site serves a different folder than the scripts live in** — update the folder the site serves, or update this folder and repoint the site at it, or abort.

The resolved site and app pool names are written back to `deploy.config.json`, so the next update does not ask again. The app pool to stop and start is always read from the site itself.

## Configuration notes

- **Site-specific settings** (connection overrides, auth mode, seed password) go in `appsettings.Production.json` (preserved across updates) or environment variables — never in `appsettings.json`, which each update overwrites.
- **Environment variables** for the app (`ASPNETCORE_ENVIRONMENT`, optional `ITKB_Auth__SeedPassword`) are written into `web.config` by `install.ps1` and re-applied by `update.ps1`.
- The **self-signed cert** makes browsers warn; import a CA-issued cert into `LocalMachine\My` and set `Https.CertSubject` to its CN to use it instead.
- `UpdatePath` is editable from the app's Account & settings page (admin-only); see **Update path resolution** above.
