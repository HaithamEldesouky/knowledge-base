# IT Knowledge Base

An internal, on-prem knowledge base for the IT team, built with **ASP.NET Core 10 (Razor Pages)**, **EF Core**, and **SQLite**. Everything runs locally — no cloud, no external services at runtime (all front-end libraries are vendored).

> **Portfolio copy.** I built this for the IT team I work in, where it runs in production on IIS. This repository is a generic version: every name, address and article in it is sample data.

![Dashboard](docs/screenshots/01-dashboard.png)

| | |
| --- | --- |
| ![Approvals: each field as it is now and as proposed](docs/screenshots/14-approvals.png) | ![A newcomer's roadmap, followed by their mentor](docs/screenshots/10-newcomer.png) |
| ![Search, with semantic matches](docs/screenshots/09-search.png) | ![Dark mode](docs/screenshots/15-dark.png) |

**Stack:** .NET 10 · Razor Pages · EF Core + SQLite · Quill editor · local ONNX embeddings (all-MiniLM-L6-v2) for semantic search · xUnit (750+ tests) · GitHub Actions release pipeline · scripted IIS deployment with in-app update and automatic rollback.

## Sections

- **Projects** — main platforms/tools (SCVMM, MDT, Asset Manager, TrueNAS…) shown as a card grid. Each has a *How to use* tab and a *Build & setup docs* tab (rich text with images, videos, tables and callouts), a **project owner**, tags, and file attachments.
- **Solutions** — documented fixes for recurring issues, grouped by category (Network, Teams, VPN, Accounts…).
- **Scripts** — ready-to-run scripts with syntax highlighting and a one-click **Copy** button. PowerShell/cmd scripts get a **Run** button (downloads a `.bat` launcher you double-click to run); other languages get a **Download** button (saves the code as a file). A script can be linked to a Solution and/or a Project.
- **Tasks and Reports** — recurring tasks, reports and records (Azure Consumption, Servers Weekly Backup, Hardware Inventory, Subscriptions, Software Violation), grouped by category with attachments.
- **Systems Owners** — an ownership directory: which system/service is owned by whom (e.g. `learning.example.com` → *Jane Doe, John Roe*). A simple searchable table, added/edited in a popup.

All content is created and edited **in the browser** — no code changes needed — via the *+ New* and *Edit* buttons.

## Features

- **Login & per-user permissions** — username/password sign-in against a local Users table. Instead of fixed roles, an admin ticks **what each person may do**: **Read** (see content), **Write** (create and edit), **Delete** (remove content) and **Mentor** (newcomer duties only — it grants nothing on the knowledge base itself). **Admin** holds all of them, manages users and settings, and is the only approver. The capabilities are independent, so you can give someone Write without Delete. Changes take effect the next time that person signs in. Edits record **who** changed what, and each item tracks a **view count**.
- **Account & settings** page — change your own password; admins can add/delete users, set each user's capabilities, **reset a user's password**, edit **email/SMTP settings**, and download/restore backups.
- **Favorites** — pin any item with the **★** button; your pins appear in *My favorites* on the dashboard (per user).
- **Email notifications** — sends a mail to the configured recipients when content is created (and edits, if enabled). See *Email notifications* below.
- **Global search** with **live suggestions** (type in the header box) across all sections; case-insensitive. Also searches **inside attachments** — text is extracted from PDFs, Word, Excel, PowerPoint and text/code files on upload, so a search can match content buried in a file.
- **AI semantic search** *(on-prem)* — finds results by **meaning**, not just keywords (e.g. “my vpn keeps dropping” surfaces the “reconnect VPN” solution with no shared words). It runs a small embedding model **in-process on the server** — no cloud, no external service — layered **on top of** keyword search (exact matches still win; semantic matches are added and flagged ✨). **Always on** when the model is present, and the index **refreshes automatically** on every content/attachment change (no manual reindex). See `docs/adr/0002-local-semantic-search.md`.
- **Newcomer roadmap** — a **learning path** for new team members (VPN → Active Directory → servers → our tooling…), reached from the header **☰ Menu → Newcomer**. Admins and mentors write a **shared template** under *Newcomer → Manage steps* — stages, a rich page per step with images and attached files. Each newcomer starts from that template, and their mentor can **tailor their copy**: rewrite a step for them, **skip** one they don't need, or **add a step only they get** — everybody else's roadmap is untouched. An admin pairs each newcomer with a **mentor** on *Account & settings*; the mentor follows progress under *My newcomers*, is told (bell + email) as steps are ticked, and **confirms the handover** at 100%.
- **Browse by topic** — every category across Solutions, Tasks and Reports in one place; pick a topic to see everything in it. Reachable from the dashboard.
- **Related items** — optionally link any item to any other (Solution ↔ Script ↔ Project ↔ Task report). Links are never required and show on both ends; editors add/remove them with an inline picker.
- **My Lists** — each user can create their own named lists (collections of items), private to them, via **✚ Save to list** on any item. Managed under *your name → My lists*.
- **Export & import** — download any Project, Solution, Script or Task report as a Word file plus its media (a zip); on a Create page, import a `.docx` or that zip to start from it (it only fills the form).
- **JSON API** — an admin can enable an API under `/api/v1` (Account & settings → API access) guarded by an `X-Api-Key` header, so other internal tools can work with the KB. Create **multiple named keys** and revoke any one independently; the API is **rate-limited** (120 requests/min per key). Choose a mode: **read-only** (GET only) or **read & write** (also `POST`/`PUT`/`DELETE` to create, edit and delete content). Endpoints: `/projects`, `/solutions`, `/scripts`, `/reports`, `/system-owners`, `/search?q=`, plus `/{id}` for details. GET reads never return drafts; writes are HTML-sanitized, versioned (a revision is captured on update), and **recorded in the Activity log** against the key's name. Project reads/writes also carry the **owner + editor allow-list**, so integrations respect the same ownership as the site.
- **Draft / Publish** — save any item as a **draft** (uncheck *Published* on the form). A draft is visible only to **the person who saved it** (and to admins) until it's published — hidden from every other reader and editor everywhere at once: lists, search, dashboard and links.
- **@mentions & notifications** — mention a teammate in a note (type `@`, pick from the list). They get an in-app notification; a **🔔 bell** in the header shows the unread count, with a full *Notifications* page.
- **Tags** on every item with click-to-filter; **sort** (name / recently updated / most viewed / category / language) and a **grid ⇄ list** view toggle per section (remembered per browser).
- **Attachments** — attach downloadable files (runbooks, configs, `.ps1`, PDFs, Office docs, zips…) to any item.
- **Version history** — every edit snapshots the previous version. Each item’s page carries a **version switcher**: **v1 made by** whoever wrote it, then **Last edited by** … for each version after, with the fields that changed. Open any past version read-only, or **restore** it (also from the *History* button). Deleting a user never rewrites this — their name stays on the versions they wrote.
- **Pictures everywhere** — card thumbnails on every item; editors can change any card's photo inline with the **✎ Photo** button, or upload one on the edit form.
- **Dark mode** — follows the OS light/dark setting until you pick one with the header toggle (remembered per browser).
- **Dashboard** — section cards plus *My favorites*, *Recently updated* and *Most viewed*.
- **Rich editor** (Quill) — headings, lists, code blocks, links, **inline images & videos** (upload or paste), **tables**, and **callout** boxes. Saved HTML is sanitized server-side (protects against stored XSS).
- **Backup & restore** — from *Account & settings*: download a zip of the database + all uploaded files, or restore from one (admins only).
- **In-app update** — from *Account & settings → Update* (admins only): upload a release package or pick a release from GitHub (a token pasted each time, never stored). A backup is taken first. The server's update helper installs the release behind an *Updating* page, and if the site doesn't come back it puts the previous version and data back automatically. **Roll back to x.y** does the same on request.

### Version number

The footer shows the app version, set in `appsettings.json` → `AppInfo:Version`. Convention: **major** changes bump the minor (`1.8` → `1.9`); **minor** changes/fixes bump the patch (`1.8.2` → `1.8.3`).

---

## Authentication

Controlled by `appsettings.json` → `Auth:Mode`:

- **`"Local"`** (default) — username/password sign-in against the local **Users** table, with **per-user capabilities** (Read / Write / Delete / Mentor, plus Admin). On a fresh database one bootstrap admin account is seeded: username **`admin`**, with the temporary password from `Auth:SeedPassword` (see below), forced to change on first sign-in. Sign in as `admin`, then add your real users on the **Account & settings** page.
  Set the temporary password per environment via `Auth:SeedPassword` — in `appsettings.<Environment>.json`, [user-secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets), or the `ITKB_Auth__SeedPassword` environment variable. **Don't commit a real password**; the value in `appsettings.json` is a placeholder.
  Admins manage users (add/delete, set capabilities, reset password) and change your own password on the **Account & settings** page.
- **`"Windows"`** — sign in with Windows/AD. Everyone authenticated can view; only members of the AD groups in `Auth:EditorGroups` can edit and delete (empty list = any authenticated user). Windows mode doesn't consult the Users table, so there are no per-user capabilities there. On IIS, enable Windows Authentication (disable Anonymous) for the site.
- **`"Open"`** — no login; everyone can view and edit (`Auth:DevUser` is the recorded name). Handy for a quick local trial only.

**Security:** in Local/Windows mode, every page, download, upload, search-suggestion and `/media` file requires sign-in (static CSS/JS stays public so the login page renders). Rich-text HTML is sanitized on save. **Sessions time out after 1 hour idle** (sliding; configurable via `appsettings.json` → `Auth:SessionIdleMinutes`); ticking **Keep me logged in** at sign-in keeps you signed in for 14 days instead.

---

## Email notifications

Configured by admins on **Account & settings → Email notifications & SMTP** (stored in the DB, editable at runtime):

- **Enable notifications**, and choose **on new content** and/or **on edits**.
- **Recipients** (comma-separated) — set your team's addresses here (empty by default).
- **SMTP host** — your internal relay host and **port** (commonly `25` on the corporate network). Placeholders ship in the defaults; set the real host on this page.
- **From address** — use a **real, provisioned mailbox**. A non-existent sender triggers Exchange's *External Sender* caution banner; to avoid it, have the mail team provision that address as a real shared mailbox (or add an allow/transport rule + SPF entry for the sending host).
- **Send test email** button verifies delivery. Sending never blocks a save — failures are logged and reported, not thrown.

---

## Prerequisites

- **.NET 10 SDK** to build/run (`dotnet` on `PATH`).

## Run locally

```bash
dotnet run --urls "http://localhost:5099"
```

Open <http://localhost:5099>. The database, sample content and user accounts are created automatically on first run. Sign in with any seeded account and the temporary password, then set your own.

## Where the data lives

Everything at runtime is under **`App_Data/`**:

- `App_Data/kb.db` — the SQLite database (projects, solutions, scripts, reports, users, attachments metadata, revisions).
- `App_Data/uploads/` — uploaded images, videos and attachments.

**To back up**, use the *Download backup* button (Account & settings) or copy the whole `App_Data` folder. These files are excluded from git on purpose.

---

## Deployment (IIS)

The app is published **self-contained** for `win-x64` (it bundles the .NET runtime), so the server needs only IIS and the ASP.NET Core Hosting Bundle's IIS module (`AspNetCoreModuleV2`) — no framework install. Deployment is fully scripted under [`deploy/`](deploy/); see [deploy/README.md](deploy/README.md) for the details:

- **`build-package.ps1`** (build machine) — `dotnet publish` self-contained, then zips `app/` + the deploy scripts + a version manifest into `ITKnowledgeBase-<version>-win-x64.zip`.
- **`install.ps1`** (server, elevated) — first-time install: app pool (*No Managed Code*), site, HTTP/HTTPS bindings, a certificate, and `App_Data` write permissions. Driven by `deploy.config.json`, or run `-Interactive` to be prompted.
- **`update.ps1`** (server, elevated) — redeploys a newer (or `-Reinstall` the same) package, **preserving `App_Data`** (kb.db + uploads) and `appsettings.Production.json`; EF migrations apply automatically on restart. It ends by registering the update helper.
- **`update-helper.ps1`** + **`register-helper.ps1`** (server) — a scheduled task running every minute as SYSTEM. It carries out the updates and rollbacks requested from *Account & settings → Update*, and rolls back by itself when an update breaks the site. If the card says the helper isn't set up, run `register-helper.ps1` directly (one-line command in [deploy/README.md](deploy/README.md)).

**Cutting a release:** push a version tag. The `Release` GitHub Action ([`.github/workflows/release.yml`](.github/workflows/release.yml)) builds the package and attaches it to the GitHub Release for that tag — no manual steps:

```bash
git tag -a v1.8 -m "v1.8 — ..."
git push origin v1.8
```

> **Site-specific config** (auth mode, SMTP, seed password) belongs in `appsettings.Production.json` or environment variables — never in `appsettings.json`, which each update overwrites. `install.ps1` writes `ASPNETCORE_ENVIRONMENT` (and an optional seed password) into `web.config`.
> **HTTPS** uses a self-signed cert by default (browsers show "Not secure"); to use a trusted cert, import it into `LocalMachine\My` and set `Https.CertSubject` in `deploy.config.json` to its CN.
> **Max upload** is 200 MB/file (`FileStorageService.MaxBytes`; for large videos also raise IIS `requestLimits/maxAllowedContentLength`). A backup **restore** takes up to 4 GB (`ApiEndpoints.MaxRestoreBytes`; `web.config` sets IIS request filtering site-wide to it and the app enforces the smaller limits per endpoint — never add a per-path `<location>` block, which takes that path away from the app on IIS); the server needs about 3× the zip in free disk while it runs.

## Notes / options

- **SQL Server** instead of SQLite is a small change: swap `UseSqlite(...)` for `UseSqlServer(...)` in `Services/ServiceRegistration.cs`, add the SqlServer EF package, regenerate migrations.
- Card/sample images in `wwwroot/img/seed/` come from **Wikimedia Commons** (freely licensed). Replace any via the ✎ Photo button.

## Project layout

See **Where things are** in [CLAUDE.md](CLAUDE.md) — the single description of the folder layout — and `docs/adr/0003-modular-layout.md` for why it is split this way.
