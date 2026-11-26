# 3. Modular layout: one content pipeline, feature-split files

Date: 2026-09-26

## Status

Accepted

## Context

The codebase had grown files that neither a contributor nor an agent could traverse in one read, and behaviour that had to be changed in many places at once:

- **Four content types copy-pasted across 12 page models.** Create, Edit and Details for Project, Solution, Script and Report each re-implemented the same sequence — thumbnail upload, Created/Updated stamps, save, revision snapshot, activity log, change email, view-count bump, and loading attachments/favorite/comments. A fix to one step meant twelve edits.
- **Per-type API sections.** The public v1 API held all five resource types in one file, one near-identical read/write section per type.
- **Two ~400-line endpoint files.** `ApiEndpoints` (internal) and `ApiV1Endpoints` (public) each mixed every feature in one `Map` method.
- **A ~500-line Settings page.** `Pages/Account/Settings` held password, backup, users, email and API-key UI and handlers in one view and one page model.
- **Program.cs** carried service registration, database migration/seeding and three one-time backfills alongside the pipeline.

## Decision

- **`ContentService` is the deep module for content items**, over a narrow `IContentItem` interface (Id, Title, ThumbnailUrl, ViewCount, Created/Updated stamps). `CreateAsync`, `UpdateAsync(type, existing, apply, thumbnail)` and `DeleteAsync` own the whole save sequence; `BumpViewCountAsync` and `LoadPanelsAsync` serve Details pages. Page models keep only what differs per type: access checks, validation, sanitising, the field copy (the `apply` lambda) and dropdown lists.
- **Endpoints are feature-split partial classes.** `ApiEndpoints.cs` holds only `MapKbApi`, calling one `MapX` per `ApiEndpoints.<Feature>.cs`. `ApiV1Endpoints.cs` holds the group, its key/audit filter, shared helpers and input records; each `ApiV1Endpoints.<Type>.cs` holds that type's reads and writes.
- **Large views become partial views.** Settings renders `_SettingsPassword/Backup/Users/Email/Api`, and `SettingsModel` is a partial class split by the same features. The Contacts add/edit modal moved to `_ContactModal`.
- **Registration and startup leave Program.cs.** `Services/ServiceRegistration.cs` (`AddKbServices`) registers every service; `Data/DatabaseStartup.cs` (`InitializeDatabase`) migrates, seeds and runs `Data/StartupBackfills.cs`.

Behaviour is unchanged; `Tests/ContentServiceTests.cs` pins the pipeline.

## Consequences

- A change to the content save sequence is a one-place edit in `ContentService`, and a new content type gets it by implementing `IContentItem` and calling the service.
- Each file now has one reason to change and fits in a single read; the largest endpoint file is under 150 lines.
- Finding code means knowing the feature name: the file name is the feature (`ApiEndpoints.Links.cs`, `SettingsModel.Users.cs`). `CLAUDE.md` maps them.
- The public v1 write endpoints still write through `AppDbContext` directly with their own revision capture and a filter-level audit; they do not use `ContentService`.
- New code follows the modular rule in `docs/CODING_STANDARDS.md`: split by feature before ~250 lines, share a sequence through one service.

## Deliberately not done

- **No generic base PageModel.** The page models now differ only in fields, lists and access checks; a base class would hide those differences behind virtual hooks and couple twelve pages to one inheritance chain, for no saving beyond what `ContentService` already gives.
- **No per-type descriptor table** (a registry mapping each type to its DbSet, fields, routes). `ContentTypes` already covers the lookups that are needed; a table would be an abstraction with no second use today.
- **Index pages untouched.** Their queries, filters and sort orders genuinely differ per type; there is no shared sequence to extract.
- **CSS/JS not split.** `site.css`, `site.js` and `kb-editor.js` are served as-is with no bundler; splitting them would add a build step or extra requests without a change that needs it.
- **No repository layer.** EF Core's `DbContext` already is the unit of work, and draft visibility is enforced by the global query filter (ADR 0001); a repository would wrap it without adding a rule.
