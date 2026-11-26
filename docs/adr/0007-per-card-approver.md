# 7. One Approver per card

Date: 2026-10-19

## Status

Accepted. Supersedes the "admins are the only approvers" wording of ADR 0004; the seam that ADR chose is unchanged.

## Context

ADR 0004 put approval at the `ContentService` seam and made every admin the approver of everything. In practice each dashboard card (Projects, Solutions, Scripts, Tasks and Reports, Queue) has someone who owns its content and is the right person to review it — and that person is often not an admin. Admins reviewing a card they do not own slows the queue and adds no judgement.

## Decision

Each card has an **Approver**: **Any admin** (the default) or **one named user**, admin or not. A card is a content type from `ContentTypes.All`; attachments, notes and links belong to their parent item's card, which is a pending change's `TargetType`.

- A named Approver is the **only** person who can approve or reject that card's changes. Admins cannot.
- They see only their cards' changes in `/Approvals` (`ApprovalService.QueueAsync`, `PendingCountAsync`, `DecidedAsync`), and the queue link and badge show for anyone who approves at least one card (`IsApproverAsync`).
- Their own writes on that card apply directly, as an admin's do. Admins' own writes still apply directly on every card.
- The bell and mail for a new submission go to the card's Approver: the named user, or every admin. Only the admin case falls back to the general recipients list.
- Deleting the named user resets the card to Any admin. Pending changes are not moved: they follow whoever is the card's Approver now.

The setting is a `CardApprover` row per named card (no row = Any admin), set by an admin on Account & settings → Permissions through `ApprovalService.SetApproverAsync`. The gate is `ApprovalService.RequiresApprovalAsync(card)`, asked by `ContentService` and by the attachment, comment and link endpoints; deciding is gated by `CanDecideAsync(card)`.

## Consequences

- The ADR 0004 seam still holds: one question, asked in the same places, now with the card as its argument.
- An admin can lock themselves out of a card's reviews by naming someone else. They can always hand it back, because only admins edit the setting.
- A named Approver who is not an admin approves a draft they cannot otherwise see: approval loads the target with `IgnoreQueryFilters()`, as before.
- The v1 API and newcomer steps stay exempt, as in ADR 0004.
