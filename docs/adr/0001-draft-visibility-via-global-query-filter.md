# 1. Draft visibility via a global EF query filter

Date: 2026-09-20

## Status

Accepted

## Context

Every content item (Project, Solution, Script, Report) has an `IsPublished` flag. A draft (`IsPublished = false`) must be hidden from readers but remain visible to the editor who last touched it and to admins.

That visibility rule is read in many places: list pages, details pages, search, the dashboard, the internal API, cross-link resolution, and My Lists. If each query applied the rule itself, the rule would be duplicated across dozens of call sites, and a single missed `WHERE` clause would leak an unpublished draft to readers — a silent correctness-and-confidentiality bug.

The alternatives considered:

- **Per-query filtering** — each query adds its own predicate. Maximally explicit, but unenforceable: nothing stops a new query from forgetting it, and the rule drifts as it is re-typed.
- **A repository/service layer** that all reads funnel through. Centralizes the rule, but adds an abstraction the app does not otherwise need and does not stop code from querying the `DbSet` directly.
- **A global EF Core query filter** on the content entities. One definition, applied automatically to every LINQ query against those entities.

## Decision

Define the visibility rule once, as a global query filter in `AppDbContext`, on each content entity:

```
e => e.IsPublished || SeeAllDrafts || e.UpdatedBy == CurrentEditor
```

where `SeeAllDrafts` and `CurrentEditor` derive from the injected `IUserContext` (admin flag and current user name). The filter applies to every query automatically. Code that legitimately needs unfiltered access — the public v1 API loading drafts by key, restore paths — opts out explicitly with `IgnoreQueryFilters()`.

## Consequences

- Lists, details, search, dashboard, and the internal API hide others' drafts with no per-query code. **Do not re-filter for draft visibility in individual queries** — it is redundant and risks diverging from the canonical rule.
- The rule lives in exactly one place; changing draft visibility means editing one filter.
- Every read carries an implicit `IUserContext` dependency. Contexts without a real user (seeding, background jobs) must supply a `IUserContext` that resolves sensibly, or call `IgnoreQueryFilters()`.
- Draft-aware writes must maintain the fields the filter reads: edit handlers set `existing.UpdatedBy` and copy `IsPublished`. A new `IsPublished` migration column must default to `true` so existing rows stay published.
- Any code path that must see unpublished rows regardless of user (API by key, restore, admin tooling) must remember to call `IgnoreQueryFilters()` — the safe default now hides drafts, so forgetting fails closed (too little data) rather than open (a leak).
