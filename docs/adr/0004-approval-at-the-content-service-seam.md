# 4. Approval intercepts at the ContentService seam

Date: 2026-09-27

## Status

Accepted

Who approves is superseded by [ADR 0007](0007-per-card-approver.md): each card has an Approver, any admin or one named user.

## Context

Only admins may publish changes to the knowledge base. Everything a non-admin does — creating, editing or deleting a content item, attaching a file, adding a note or a cross-link, changing a card's photo, title or description — has to land in a queue an admin approves or rejects, and the live content must not move until they do.

The obvious place to put that gate is each write's own call site. There are a lot of them: four Create pages, four Edit pages (each with a delete handler), and the attachment, comment, link, thumbnail and card endpoints. Gating at every call site means the rule is re-typed in fifteen places, and a new content type or endpoint silently escapes it.

The alternatives considered:

- **A gate per handler.** Explicit, but unenforceable and duplicated; a forgotten check publishes a non-admin's change straight to production content.
- **Middleware on the write routes.** Catches the HTTP request, but at that point the change is a form post, not a domain change — it cannot produce a reviewable field-level diff, and it cannot tell an item edit from a favourite toggle without re-parsing each route's shape.
- **Intercept in the service that already owns the write sequence.** `ContentService` is the one place a content item is created, updated or deleted; the remaining write paths (attachment, comment, link) are a short, closed list of endpoints.

## Decision

`ContentService.CreateAsync` / `UpdateAsync` / `DeleteAsync` ask `ApprovalService.RequiresApproval` (`!IUserContext.IsAdmin`) first. When approval is needed they record a `PendingChange` and return `SaveOutcome.PendingApproval` instead of touching the row; callers report that to the user rather than redirecting as if it were saved. The attachment, comment and link endpoints ask the same question and submit the same way.

A pending update is built against a **detached clone** of the item: the page's own field-copy lambda runs against the clone, so nothing the caller does can reach the change tracker. The clone's fields become the payload, the live item's fields the before-snapshot, and the queue diffs the two.

Approving replays the change as-is. Content items go **back through `ContentService`** — the approver is an admin, so the same call now writes directly, producing the revision, the activity entry and the notification email a direct save would, but stamped with the original author. `ApprovalService` therefore resolves `ContentService` from the service provider at approval time rather than taking it in the constructor, which would close a dependency loop.

The public `/api/v1` surface is exempt: it writes through `AppDbContext` directly, never `ContentService`, and its keys are admin-issued.

## Consequences

- One rule, one place. A new content type inherits approval by calling `ContentService`, and gets nothing to remember.
- Callers must handle `SaveOutcome.PendingApproval`; a create in particular has no id to redirect to.
- Only one change may be pending per item — a newer submission supersedes the older one, so an admin never reviews a stale stack for the same article.
- Approving replays a payload captured earlier. If the live item moved in between (another admin edited it), the approved payload wins, as "apply the change as-is" requires; the superseded item's revision history records what was overwritten.
- A field must be a scalar property to travel in a payload. A project's editor allow-list is carried explicitly (`__editors`); any future non-scalar field needs the same treatment or it is silently dropped.
- The API v1 exemption means an admin-issued key bypasses review by design. Revoking a key is the control, not the queue.
- Newcomer roadmap steps are a second exemption (2026-09-28, issue #16). Steps are not content items and are managed only by admins and mentors, who edit them directly. `RoadmapItem` therefore does not implement `IContentItem` and saves through `RoadmapService`. `/api/attachments` allows `OwnerType = "RoadmapItem"` explicitly, gates it on admin or mentor, and skips `ApprovalService` for it.
