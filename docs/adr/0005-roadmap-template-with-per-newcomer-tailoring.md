# 5. One roadmap template, tailored per newcomer in the same table

Date: 2026-09-28

## Status

Accepted

## Decision drivers

Every newcomer should start from the same checklist — the team's agreed onboarding path — but no two newcomers are the same. A mentor needs to say "you don't need the SCVMM step", "for you this one is different", or "also shadow the on-call rota", without editing what the next newcomer will see.

## Context

Until now `RoadmapItem` was a single global list. Everyone's checklist was that list, and `RoadmapProgress` recorded ticks against it. Adding per-person changes could go three ways:

- **Copy the template per newcomer on assignment.** Simple to read, but the template stops being a template: fixing a typo in it never reaches the people already onboarding, and there is no way to tell "the mentor changed this" from "the template used to say that".
- **A separate override table.** `RoadmapOverride(NewcomerUsername, RoadmapItemId, Title?, …, Hidden)` beside `RoadmapItem`. Keeps the template pristine, but every field on a step has to be nullable-duplicated in the override, and adding a field to a step means adding it twice. Extra steps still need a home.
- **One table, three kinds of row.** A `RoadmapItem` is a template step, one newcomer's override of a template step, or one newcomer's extra step, decided by two nullable columns.

## Decision

`RoadmapItem` gains `NewcomerUsername` and `TemplateItemId`:

| `NewcomerUsername` | `TemplateItemId` | the row is |
| --- | --- | --- |
| null | null | a **template** step — everyone starts with it |
| set | set | that newcomer's **override** of a template step; `IsActive = false` means **skipped** |
| set | null | an **extra** step only they get |

`Services/RoadmapPlan.cs` is the only code that resolves the three into a checklist: take the template, swap in this newcomer's overrides, append their extra steps, drop the inactive ones, order. `RoadmapService` writes (tailor, reset, save, delete, tick) and `MentorService` counts progress; **both read the plan**, which is why the plan is its own service — putting the resolution in either one would make the two services depend on each other.

Tailoring moves the newcomer's tick from the template row to their copy (and back on reset), so customising a step they already ticked never costs them progress. Deleting a template step deletes every override of it.

`/GetStarted/Manage` edits the template with no `?newcomer=` and one person's copy with it, gated by `MentorService.ResolveTailorTargetAsync`, which reuses the same "may I track this newcomer" rule as the checklist itself.

## Consequences

- A field added to a step is added once and works for template, override and extra rows alike.
- The template stays live: a template step edited in place changes it for everyone who has not had that step tailored.
- Totals are per newcomer, so nothing may count `RoadmapItems` globally any more. The dashboard counts template rows (`NewcomerUsername == null`); `MentorService` asks the plan.
- Two nullable columns carry meaning by their combination. `RoadmapItem.IsTemplate` and the table above are the documentation of that; the columns are indexed together.
- A tailored step is reachable only from its newcomer's roadmap (`RoadmapService.BelongsTo`), so a step written for one person is not an unlisted page anyone can open by id.
- The migration is additive — every existing step becomes a template step, and every existing checklist is unchanged.
