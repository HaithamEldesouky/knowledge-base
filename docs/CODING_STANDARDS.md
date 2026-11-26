# Coding standards

The conventions this repo actually holds, derived from its code. Where this file is silent, copy the code around the change. `CLAUDE.md` maps which file to edit; this file says how to write it.

## Layout and namespaces

- Use file-scoped namespaces: `namespace ITKnowledgeBase.<Folder>;`. The namespace follows the folder: `Services/` → `ITKnowledgeBase.Services`, `Pages/Solutions/` → `ITKnowledgeBase.Pages.Solutions`. Tests use `namespace Tests;`.
- Put one entity per file in `Models/`, named after the entity. A tightly bound pair may share a file (`UserList.cs` holds `UserList` + `UserListItem`); small view-model records get their own file too.
- Open each C# type with a one-paragraph `/// <summary>` saying what it owns.

## Keep it modular

- Split a file by feature (partial class / partial view) before it grows past ~250 lines. Name the parts `<Type>.<Feature>.cs` (`ApiEndpoints.Links.cs`, `SettingsModel.Users.cs`) and partial views `_<Page><Feature>.cshtml` (`_SettingsApi.cshtml`).
- A sequence shared by content types lives in one service and is called, never copied. `ContentService` is the pattern: one deep method per operation, a narrow interface (`IContentItem`), callers pass only what differs (the `apply` field-copy lambda).
- Add only the abstractions, parameters and config that today's code uses. A second caller justifies a helper; a hypothetical one does not.

## Services

- Services are plain classes with constructor injection, registered in `Services/ServiceRegistration.cs` (`AddKbServices`) — never in `Program.cs`. Scoped by default; singleton only for stateless or process-wide ones (`FileStorageService`, `HtmlSanitizerService`, `EmbeddingService`, `BackupService`, `AttachmentTextExtractor`, `FeaturedVideoService`, `SearchIndexInterceptor`).
- Store dependencies in `private readonly` `_camelCase` fields, assigned on one line in the constructor.
- Signal a user-facing rejection with `InvalidOperationException(message)` and nothing saved; the page model catches it into `ModelState`.
- Async methods end in `Async` and take a `CancellationToken ct` where the caller has one (endpoints always do).

## Endpoints

- Each feature is a `static partial class` file with a `private static void MapX(WebApplication app, bool requireLogin)` (v1: `MapV1X(RouteGroupBuilder v1)`). Register every `MapX` in `MapKbApi` (`Endpoints/ApiEndpoints.cs`) or `MapKbApiV1` (`Endpoints/ApiV1Endpoints.cs`).
- Write handlers as lambdas that inject services as parameters and return `Results.*`. A handler a test calls directly may be a named `public static` method instead (`ApiEndpoints.UploadAttachmentAsync`). Gate in the first line (`if (!user.IsEditor) return Results.StatusCode(403);`), then `if (requireLogin) ep.RequireAuthorization();` after the map call.
- In v1, write endpoints start with `if (Denied(http) is { } d) return d;`, validate with `Bad(...)`, and put request shapes as `*Input` records at the bottom of `ApiV1Endpoints.cs`.

## Page models

- Keep handlers thin: gate → bind/validate → call the service → redirect.
  - Gate: `if (!_user.IsEditor) return RedirectToPage("/AccessDenied");` (Projects: `ProjectAccess.CanEdit` / `CanManage`).
  - Bind: `[BindProperty] public <Entity> <Entity>`, `[BindProperty] public IFormFile? Thumbnail`; on invalid `ModelState`, reload lists and `return Page()`.
  - Save: `ContentService.CreateAsync` / `UpdateAsync(type, existing, CopyFields, Thumbnail)` / `DeleteAsync`; Details uses `BumpViewCountAsync` + `LoadPanelsAsync`.
- Dropdown data goes in a private `LoadListsAsync()` filling `ViewData`.
- Share a form between Create and Edit as a `_<Entity>Form.cshtml` partial rendered with `HtmlFieldPrefix = "<Entity>"`; `_RichEditor` takes the full `InputName` (`"Solution.ContentHtml"`).

## Data and security rules

- Sanitise every HTML field on save with `HtmlSanitizerService.Sanitize` — in the Create handler, the Edit `apply` lambda, and v1 write endpoints.
- Draft visibility is the global query filter in `AppDbContext`; write queries without a draft predicate. Call `IgnoreQueryFilters()` only where drafts must be reachable regardless of user (v1 API writes, indexing, restore, draft-aware title resolution). See ADR 0001.
- Edit handlers copy `IsPublished`; `ContentService` stamps `UpdatedBy`, which the filter reads.
- Case-insensitive search lowers both sides: `x.Title.ToLower().Contains(q.ToLower())`. SQLite `Contains` is case-sensitive.
- Resolve content types, details URLs and titles through `Services/ContentTypes.cs`; iterate `ContentTypes.All` rather than listing the four types.
- Migrations are additive and applied on startup. Edit a new `IsPublished` column to `defaultValue: true`.

## Razor

- Escape a literal `@` inside inline `<script>` as `@@`.
- Write `@(version)` where text precedes `@` (`v@version` parses as an email).
- Name locals something other than `page` — it collides with `@page`.
- `_Layout` already renders `_ValidationScriptsPartial`, so jQuery unobtrusive validation is live on every page that uses the layout — don't add the scripts per page. A page with `Layout = null` (Login) has no client-side validation and relies on the server.

## Tests

- xunit, in `Tests/`, one file per service (`<Service>Tests.cs`); feature-wide rules may get their own file (`DraftVisibilityTests.cs`).
- Build the DB with `TestDb` (in-memory SQLite via `EnsureCreated`) and the user with `FakeUser.Editor/Admin/Viewer` from `TestHelpers.cs`; use `t.As(user)` to read as someone else. Construct services directly with `NullLogger<T>.Instance`.
- Name tests `Method_expected_behaviour` (`Create_stamps_user_and_logs_activity`), arrange/act/assert separated by blank lines.
- Run `dotnet test Tests/Tests.csproj` before committing.

## Commits

- Subject is `<area>: <what changed>`, lower-case after the prefix: `refactor: split public API v1 into one file per content type`, `docs: …`, `cleanup: …`, or a file/area name (`build-package: …`). Release commits lead with the version: `1.8.2: …` / `v1.10: …`.
- One concern per commit; the subject says what changed, the body (if any) says why.
