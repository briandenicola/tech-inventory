# F046: Notification Bell for Changes Made Outside the UI

**Status**: promoted → [`specs/008-notification-bell/spec.md`](../008-notification-bell/spec.md)
**Priority**: P2
**Effort**: M
**Value**: high
**Risk**: medium (schema migration on `AuditEvents`)
**Target release**: TBD
**Created**: 2026-12-16
**Owner**: Brian

## Problem
Devices can now be created and deleted with API keys (spec 005), and MCP
write tools may follow spec 006, which is read-only today. Nothing in the UI
tells you when that happens. On 2026-12-16 Brian created a device through the
API and saw no sign of it in the app until he went looking for it.

The audit log can't fill this gap today. **It records no channel.**
`ApiKeyAuthenticationHandler.BuildClaims` issues the key owner's ID as
`sub`/`oid` (so the existing policies and `ICurrentUserService` work
unchanged), and `AuditBehavior` writes that ID as `AuditEvent.Actor`. A device
created through an API key and one created in the UI by the same person
produce identical audit rows.

## Proposed Solution
1. **Record the channel on every audit event.**
   - Add `AuditEvent.Channel` (`Ui`, `Api`, `Mcp`), plus a nullable
     `AuditEvent.ApiKeySelector`.
   - Set them from the request:
     - `ApiKeyAuthenticationHandler.SelectorClaimType` present and the path
       under `/api/mcp` → `Mcp`.
     - Selector present on any other path → `Api`.
     - Otherwise → `Ui`.
   - EF migration: existing rows get `Channel = NULL`, meaning unknown.
     They are never shown in the bell.
   - Thread the channel through `ICurrentUserService` (or a sibling
     `IRequestChannel`) so `AuditBehavior` stays the only writer.
2. **Per-user read marker.** Store `NotificationsLastSeenAt` for each user
   (the user-profile / settings store from F020), server-side, so it
   follows the user across devices.
3. **API.**
   - `GET /api/notifications?since=&limit=`: `Device` audit events where
     `Channel IN (Api, Mcp)` and `Action IN (Created, Deleted)`, newest
     first, with an `unreadCount` relative to the marker.
   - `POST /api/notifications/seen`: moves the marker forward.
   - Mark both `[RejectApiKeyAuthentication]`, because the bell is a UI
     feature.
   - Update `openapi.yaml` and regenerate the client.
4. **Bell in the app header**, next to the user menu (desktop and PWA).
   - Shows an unread badge.
   - Its dropdown lists entries such as "Braun Series 9 Pro Electric Shaver
     **added** via API key `ti_ab12…`, 2 min ago".
   - A created device links to `/devices/{id}`.
   - A deleted device still links to its page: `DeleteDeviceCommand` is
     a soft delete that sets `Status = Disposed`, so the row remains.
     (An earlier draft of this item wrongly called it a hard delete.)
   - Opening the dropdown marks everything as seen.
   - Poll on focus or interval. No push or websockets in v1.

## User Stories
- As a household member, I see a badge on a bell when a device was created
  or deleted through an API key or MCP since I last looked.
- I open the bell and see what changed, through which channel and key, and
  when, and I can jump to a created device.

## Acceptance Criteria
- [ ] Every new `AuditEvent` has a `Channel`. API-key requests record `Api`
      (or `Mcp` under `/api/mcp`) and the key selector. Browser sessions
      record `Ui`.
- [ ] Creating a device with an API key makes the bell badge show 1 for every
      Admin. (v1 is Admin-only: constitution §5.7.) Creating one in the UI does not change the badge.
- [ ] Deleting a device with an API key shows a "deleted" entry naming the
      device, linking to the disposed device.
- [ ] Updates (any channel) and UI creates/deletes never appear.
- [ ] Opening the bell clears the badge, and it stays cleared on another
      device for the same user.
- [ ] Audit rows written before the migration never appear.
- [ ] An API key cannot call the notifications endpoints (403).
- [ ] Real-HTTP integration tests cover channel stamping and the
      notifications query. Component tests cover the bell (ADR 0002).

## Out of Scope
- Updates (`AuditAction.Updated`) and non-device entities (brands, tags, …).
- Push, email or OS notifications. Real-time delivery.
- Bulk or CSV import, which is UI-initiated, so `Ui`.
- MCP write tools themselves (spec 006 is read-only). This item only makes
  sure they would show up.

## Dependencies
- Spec 005 (API keys): selector claim and the `/api/mcp` mapping.
- F021 (admin audit log viewer): could add a Channel column and filter later.
- F020 / user settings storage for `NotificationsLastSeenAt`.

## Open Questions
- Is the read marker per user or per household? (Proposed: per user.)
- Should the bell include deletes of entities other than devices? (Proposed:
  no, not in v1.)
- Should a bulk API delete of N devices produce N entries or one grouped
  entry? (Proposed: N entries, capped at `limit`.)
- How long should notifications be kept? The audit log is never pruned, so
  the bell only needs `limit` and the marker.

## Notes / Research
- `src/TechInventory.Api/Authentication/ApiKeyAuthenticationHandler.cs`
  `BuildClaims`: key owner ID as `sub`/`oid`, plus `SelectorClaimType` and
  `ScopeClaimType`.
- `src/TechInventory.Application/Behaviors/AuditBehavior.cs`: the single
  writer of `AuditEvent`.
- `src/TechInventory.Api/Program.cs`: `app.MapMcp("/api/mcp")`.
- `src/TechInventory.Application/Devices/Commands/DeleteDeviceCommand.cs`:
  soft delete (`Status = Disposed`) with `beforePayload` snapshot.

## History
- 2026-12-16: created from Brian's request. Scope: API and MCP writes only,
  creates and deletes only.
- 2026-12-16: promoted to spec 008 with defaults: per-user marker, devices
  only, one entry per device on bulk delete. v1 is limited to Admins
  (constitution §5.7); the hard-delete claim is corrected.
