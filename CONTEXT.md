# CONTEXT — IT Knowledge Base

The ubiquitous language of this repo. Names here are the canonical terms; use them in issue titles, tests, refactor proposals, and code. When a name has a distinct UI label, both are given — don't drift to synonyms.

An IT knowledge base: an ASP.NET Core Razor Pages + EF Core + SQLite app where editors write and publish reference content (projects, solutions, scripts, reports), cross-link it, attach files, and expose it to readers and to an external API.

## Glossary

### Content items

- **Content item** — the four editable, publishable, taggable entities that hold rich HTML: **Project**, **Solution**, **Script**, **Task report**. All carry `ContentHtml`, `IsPublished`, tags, attachments, revisions, comments, and cross-links. The canonical list lives in `Services/ContentTypes.cs` (`ContentTypes.All`); anything that iterates content types reads it rather than re-listing them. `Services/ContentService.cs` owns the save/delete/panel sequence every content item shares (thumbnail, stamps, save, revision, activity log, email, view count, Details panels); page models call it rather than repeating it.
- **Project** — a content item that additionally has an access-control list (see **Owner**, **Project editor**). The only content item that is access-gated.
- **Solution** — a content item. **FAQ** content was merged into Solutions; there is no `Faq` entity.
- **Script** — a content item.
- **Task report** (`TaskReport`, UI label **Tasks and Reports**, route `/TaskReports`) — a content item for recurring tasks and reports; structurally mirrors Solution, plus an **Owner**. Formerly `Report`; the rename covers the entity, stored type keys, routes and public API (`/api/v1/taskreports`), with `/Reports` redirecting.
- **Draft** — a content item with `IsPublished = false`. Visible only to its last editor (matched on `UpdatedBy` == the current editor's name) and to admins (`SeeAllDrafts`). Enforced globally by an EF query filter in `AppDbContext`, not per query.
- **Published** — `IsPublished = true`; visible to everyone.

### People and access

- **Capability** — one of the four per-user, global rights an admin grants: **Read** (see content), **Write** (create and edit), **Delete** (remove content), **Mentor** (newcomer duties only — manages the newcomer steps, grants nothing on the KB). Stored as flags on `AppUser`, carried to a request as claims, read through `IUserContext` (`CanRead`/`CanWrite`/`CanDelete`/`IsMentor`). Capabilities are independent: Write does not imply Delete.
- **Mentor assignment** (`MentorAssignment`) — an admin's pairing of one newcomer with one Mentor-capability user. The mentor hears (bell always, mail when they have an address) once per roadmap step the newcomer ticks and once at 100%, then **confirms the handover**. Not a content change, so it never goes through approval.
- **Newcomer** — a user an admin has paired with a mentor. Newcomers are exactly the people who appear in the roadmap picker; a user with no pairing still has a checklist of their own but nobody follows it.
- **Roadmap template** — the shared set of steps every newcomer starts from (`RoadmapItem` rows with no `NewcomerUsername`). Admins and mentors edit it at `/GetStarted/Manage` with no newcomer selected.
- **Tailored step** — one newcomer's own version of a template step, made by **customising** it (their copy replaces the shared one for them) or **skipping** it (the copy is inactive, so it leaves their checklist). **Reset to template** drops the copy. Their tick moves with the step either way.
- **Extra step** — a step written for one newcomer only, on nobody else's checklist and not on the template.
- **Plan** (`RoadmapPlan`) — the resolver that turns the template plus one newcomer's tailored steps into their ordered checklist, and the single source of their done/total counts.
- **Track** — to open and tick someone's roadmap progress. You may track your own; a mentor may track the newcomers assigned to them; an admin may track anyone. `MentorService.ResolveTargetAsync` is the single entry point and the rule behind it governs reading and ticking alike. A mentor or admin who is not a newcomer has no checklist of their own and picks whose to track.
- **Reader** — a user who holds Read but not Write. Sees only published content, with no edit controls.
- **Editor** — a user who holds Write. May create and edit content.
- **Admin** — a user whose `Role` is `"Admin"`. Holds every capability implicitly, has `SeeAllDrafts`, manages users, API keys and settings, and, with the card's **Approver**, is one of the only accounts whose writes reach live content without review. An admin approves on every card whose Approver is "Any admin", and on no card that names a single user.
- **Account deletion** — removing an `AppUser`. It never rewrites history: everything the person authored keeps their name (content stamps, revisions, comments, the activity log, pending changes). Only personal rows go — favourites, lists, notifications, their roadmap, their mentor pairing and their project-edit grants — and the projects and task reports they owned become **N/A**. `Services/UserDeletionService.cs` owns it.
- **Owner** (`OwnerUsername`) — the user who owns a Project or a Task report. Mandatory on save, but **N/A** (no owner) is a valid explicit choice: it is what a Project or Task report with no owner holds, and what an item gets when its owner's account is deleted. A Project's owner may change its owner and editor list; a Project with N/A is editable by any editor.
- **Project editor** — a user on a Project's `ProjectEditor` allow-list, permitted to edit that Project. `Services/ProjectAccess.cs` is the single gate (`CanEdit` / `CanManage`).
- **System Owner** — the UI label for a **Contact**: a lightweight directory entry (not an app user). The route stays `/Contacts`; the entity is `Contact`.

### Approval

- **Pending change** (`PendingChange`) — a write by a non-admin, recorded instead of applied: what kind of thing changes (a content type, or `Attachment` / `Comment` / `Link`), the action (`Create` / `Update` / `Delete`), the target item, the submitted payload and the live state it would replace. Owned by `Services/ApprovalService.cs`; created at the `ContentService` seam (ADR 0004).
- **Pending approval** — the badge an item carries while a change to it is awaiting a decision. The live content is unchanged; readers see the approved version.
- **Approve** — an admin applies a pending change as submitted. It replays through `ContentService` credited to its author, so it publishes, produces a **Revision** and lands in the **Activity log**.
- **Reject** — an admin throws a pending change away. A **reason** is required and reaches the author by bell and email.
- **Superseded** — the state of a pending change replaced by a newer submission for the same item. One change is pending per item at a time.
- **Approver** — who decides pending changes on one card (Projects, Solutions, Scripts, Tasks and Reports, Queue): **Any admin** (default) or **one named user**, admin or not. A named Approver is the only person who can approve or reject on that card, sees only that card's changes, and their own writes there apply directly. Deleting that user resets the card to Any admin. Attachments, comments and links follow their parent item's card.
- **Edit then approve** — the Approver opens a pending change in the normal edit form, adjusts it, and saving approves it in one step. Still credited to the original author; the activity log and the author's notice record that it was edited before approval.
- **Approval queue** — `/Approvals`, the admin page listing pending changes with a field-level diff, and the recent decisions below it.

### Relationships and enrichment

- **Cross-link** (`ItemLink`) — a bidirectional association between two content items (A→B == B→A), managed by `LinkService` and shown in the `_RelatedItems` partial.
- **Attachment** — an uploaded file bound to a content item. Its extracted `TextContent` (PDF via PdfPig, Office via OpenXml, plain text) feeds full-text search.
- **Revision** — a point-in-time snapshot of a content item's versioned fields, captured by `RevisionService` on save; restorable from the History page. It holds the state *before* an edit: `SavedBy`/`SavedAt` say who wrote that state, `EditedBy`/`EditedAt` who replaced it.
- **Version** — one state of a content item: each revision, plus the live state as the current version. Numbered from v1 (oldest recorded); each names the fields it changed from the one before. All four content types show them in a version switcher above the body, reading **“v1 made by X”** for the first version and **“Last edited by X”** for every version after it; a past version is read-only. Restoring one is an edit (approval applies); deleting one is admin-only and direct. Authorship is a stored name, not a link to an account — deleting the user leaves every version credited as it was.
- **Comment** — a note on a content item. `@mention` text in a comment is parsed by `NotificationService`.
- **Notification** — an in-app alert (header 🔔 bell) raised by an `@mention`.
- **Favorite** — a user's bookmark of a content item.
- **My List** (`UserList` / `UserListItem`) — a per-user named collection of content items, managed by `ListService` and the `_AddToList` partial (the ✚ Save to list button).
- **Tag** — a free-text label on a content item; normalized via `TagUtil`, rendered by `_TagChips`.

### Export and import

- **Export** — downloading one article (Project, Solution, Script or Task report) as a zip: `article.docx` (a field table, then the body under headings, pictures embedded) and a `media/` folder with its thumbnail, featured video and captions, and attachments. Open to anyone who can read the article.
- **Import** — filling a Create form from a `.docx` or an export zip. It saves nothing: the person reviews the form and creates the article the usual way, so validation, sanitising and approval apply. A plain Word file works too (its first heading becomes the title). Attachments are not imported. See ADR 0006.

### Mandatory fields

- **Mandatory field** — a field a content item must have filled in to be saved: Title, Category (where the type has one), Short summary and the Details body; for a Script, Description, Language and Code. Marked with a red `*` and a "* required" legend on the form, and enforced in the form, the v1 API and later import. It applies when saving, so existing items are not broken until their next edit. Everything else (thumbnail, tags, related project, featured video, attachments) is **optional**.

### Content review

- **Stale** — a content item whose last edit and last review are both older than the **review period**. Measured as `max(UpdatedAt, LastReviewedAt)`.
- **Review period** — the one global setting (default 3 months) after which a content item turns stale. Set by an admin in Settings.
- **Mark as reviewed** — an editor's statement that a stale item is still correct without editing it. Stamps `LastReviewedAt`; it is not an edit, so it makes no Revision and no approval.
- **Content audit** — the page listing every stale content item across all types, with its last editor and, where the type has one, its owner.

### Newcomer deadlines

- **Due offset** — on a roadmap step, the number of days after a newcomer is paired with a mentor by which the step should be done. A newcomer's due date is their pairing date plus the offset; a **Tailored step** may override it. A step past its due date and not ticked is **overdue**.

### Platform

- **API key** (`ApiKey`) — a named credential matched against the `X-Api-Key` header for the public `/api/v1/*` API. Multiple keys per install; created and revoked in Account & settings.
- **Public API** — the `/api/v1/*` surface (`ApiV1Endpoints`), gated by `AppSetting.ApiEnabled`, rate-limited per key/IP, read-only unless `AppSetting.ApiWriteEnabled`. Distinct from the internal in-app API (`ApiEndpoints`, `/api/*`).
- **Activity log** (`ActivityLog`) — the audit trail, recorded via `ActivityService`: every content, attachment, note, cross-link, system-owner and newcomer-step change, every successful public-API write, and every approval decision (with the approver and the rejection reason in `Details`). Admin-only, filterable by type, action, user and date.
- **Backup** — a zip snapshot of `kb.db` (`VACUUM INTO`) plus uploads, produced and restored by `BackupService`.
- **Update helper** — the scheduled task on the server (`deploy/update-helper.ps1`, every minute, SYSTEM) that carries out update and rollback **requests** the app writes to `App_Data/update`. The app can't replace its own files, so it only stages a package, takes a backup and asks. Registered by `deploy/register-helper.ps1`. The Update card refuses to queue work while the helper's heartbeat (`helper.json`) is missing or more than 3 minutes old.
- **Rollback** — putting back the app files and data from just before the last successful update. The helper does this by itself when an update fails after touching the site; an admin can also ask for it from the Update card.

## ADRs

Architectural decisions live in `docs/adr/` (created lazily as decisions get recorded). If your work contradicts an ADR, surface it rather than silently overriding.

---

_Scaffolded starter. Extend it as terms are settled — the `/domain-modeling` skill edits this file when vocabulary or decisions get resolved._
