# Spec 008 — Notification Bell for Out-of-UI Changes

**Status**: Specified (implementation not started; awaiting approval)
**Phase**: P4 — Continuous Iteration
**Owner**: Brian
**Backlog**: [`specs/_backlog/F046-notification-bell.md`](../_backlog/F046-notification-bell.md)
**ADR**: none required for v1 (Admin-only; see §2 and §9 D-1)
**Last Updated**: 2026-12-16

---

## 1. Problem

Devices can be created and deleted with API keys (spec 005). Future MCP write
tools would do the same; spec 006 MCP is read-only today. Nothing in the UI
signals such a change. On 2026-12-16 a device created through the API only
became visible when the user went looking for it.

The audit trail can't answer "what changed outside the UI?". Two facts cause
this:

- `ApiKeyAuthenticationHandler.BuildClaims` issues the key's principal ID as
  `sub`/`oid`. This is deliberate: the existing policies and
  `ICurrentUserService` work unchanged.
- `AuditBehavior` writes that ID as `AuditEvent.Actor`.

So an API-key write and a browser write by the same person produce
indistinguishable `AuditEvent` rows. There is no channel information to build
a notification on.

## 2. Scope

### In Scope

| Area | Detail |
|---|---|
| Channel capture | Every new `AuditEvent` records the channel that caused it (`Ui`, `Api`, `Mcp`, `System`) and, for API-key requests, the key selector |
| Read marker | Per-user "last seen" timestamp, stored server-side |
| API | `GET /api/v1/notifications`, `POST /api/v1/notifications/seen` |
| Web | Bell button with unread badge and dropdown list in the authenticated header (desktop and PWA) |
| Events | `Device` events with `Action ∈ {Created, Deleted}` and `Channel ∈ {Api, Mcp}` |
| Audience | **Admin role only** (constitution §5.7: audit data is queryable by Admin only) |

### Out of Scope (Non-Goals)

- `Updated` events, and every entity other than `Device`. Default decision D-2.
- UI-originated changes, including CSV import (UI-initiated, so `Ui`).
- Member and Viewer access to the bell. Widening the audience needs an ADR
  that reconciles it with §5.7.
- Push, email or OS notifications; websockets/SSE; real-time delivery.
- Back-filling channels for audit rows written before the migration.
- MCP write tools themselves. Spec 006 remains read-only; this spec only
  makes sure they would be attributed `Mcp`.
- Per-notification dismiss or "mark unread". There is a single read marker
  per user.

## 3. User Stories

1. As an Admin, when a device is created or deleted through an API key or MCP
   since I last looked, I see an unread badge on a bell in the header.
2. As an Admin, I open the bell and see each such change: device name,
   created or deleted, which channel and key, and how long ago. I can open
   the device from an entry.
3. As an Admin who uses both phone and desktop, clearing the bell on one
   clears it on the other.

## 4. Channel Capture

### 4.1 Domain

- New enum `AuditChannel`: `Ui = 1`, `Api = 2`, `Mcp = 3`, `System = 4`.
- `AuditEvent` gains two properties:
  - `Channel` (`AuditChannel?`). `null` only on rows written before this
    migration.
  - `ApiKeySelector` (`string?`, max 64). Set only when `Channel ∈ {Api, Mcp}`.
- The constructor takes both. `ApiKeySelector` is required when
  `Channel ∈ {Api, Mcp}` and must be `null` otherwise.
- `AuditEvent` remains append-only (§4.3).

### 4.2 Resolution (request → channel)

A new Application abstraction, `IRequestOriginAccessor`
(`AuditChannel Channel`, `string? ApiKeySelector`), is implemented in `Api`
from `HttpContext`. It is evaluated in this order:

| Condition | Channel |
|---|---|
| No `HttpContext`, or `ICurrentUserService` resolves to `"system"` | `System` |
| `apikey_selector` claim present **and** request path starts with `/api/mcp` | `Mcp` |
| `apikey_selector` claim present | `Api` |
| Otherwise (Entra or Local bearer) | `Ui` |

`AuditBehavior` stays the only writer of `AuditEvent`. It reads
`IRequestOriginAccessor` once per request and stamps every entry. The Domain
and Application layers take no HTTP dependency (§2.2).

### 4.3 Persistence

- EF Core migration `AddAuditEventChannel`. It is additive: two nullable
  columns, and existing rows keep `NULL`.
- Index `IX_AuditEvents_Channel_EntityType_Action` on
  `(Channel, EntityType, Action)`. Migration comment: *serves the
  notification feed query (§5.1), which filters on exactly these three
  columns; without it the query scans the append-only, unpruned audit table*
  (§4.1). Ordering by `Timestamp` happens in memory, because the SQLite
  provider can't translate `DateTimeOffset` ordering (see plan §3).
- New table `NotificationReadMarkers`:
  - `PrincipalId` (TEXT, PK, max 256). This is the value
    `ICurrentUserService.GetCurrentUserId()` returns, so it covers both Entra
    `Owner` and `LocalUser` principals without branching.
  - `LastSeenAt` (`DateTimeOffset`).
  - Standard audit columns `CreatedAt/By`, `ModifiedAt/By`.
  - The marker is not an `IAuditable` mutation, so marking seen writes no
    `AuditEvent` (avoids write amplification).

## 5. API Contract

Both endpoints are under `api/v1/notifications`, use
`[Authorize(Policy = AuthorizationPolicies.Admin)]` and
`[RejectApiKeyAuthentication]`, and sit behind thin controllers dispatching
MediatR queries/commands (§2.4).

### 5.1 `GET /api/v1/notifications?page=1&pageSize=25`

- Pagination follows §4.2: default 25, max 200, newest first.
- An item matches when:
  - `EntityType = "Device"`,
  - `Action ∈ {Created, Deleted}`,
  - `Channel ∈ {Api, Mcp}`.

```json
{
  "items": [
    {
      "id": "guid (audit event id)",
      "occurredAt": "2026-12-16T13:02:11Z",
      "action": "created | deleted",
      "channel": "api | mcp",
      "deviceId": "guid",
      "deviceName": "Braun Series 9 Pro Electric Shaver",
      "apiKeyName": "home-assistant",
      "unread": true
    }
  ],
  "unreadCount": 1,
  "lastSeenAt": "2026-12-16T12:00:00Z | null",
  "page": 1, "pageSize": 25, "totalCount": 1
}
```

- **`deviceName`** is the device's current name, from a projection join on
  `Devices`. Deletes are soft (`DeleteDeviceCommand` sets
  `Status = Disposed`), so the row always exists. If the join misses for any
  reason, the value falls back to the name in the audit payload. If that is
  also missing, it falls back to `"Unknown device"`.
- **`apiKeyName`** is a projection join on `ApiKeys.Selector`. Revoked keys
  still resolve, because revocation is soft. If the key can't be found, the
  value is `null`.
- **The raw selector is never returned.** It is key material (spec 005 §4.5);
  the name is enough to identify the key.
- **`unread`** means `occurredAt > lastSeenAt`. When there is no marker,
  everything is unread.
- **`unreadCount`** is capped at 100 in the response. The UI shows `99+`.
- No N+1: one query with projections (§4.2), implemented in a repository
  method (`IAuditEventRepository.ListNotificationsAsync`), with no raw SQL.

### 5.2 `POST /api/v1/notifications/seen`

```json
{ "seenThrough": "2026-12-16T13:02:11Z" }
```

- Sets `LastSeenAt = max(existing, seenThrough)`. It is idempotent and never
  moves the marker backwards.
- The client sends the `occurredAt` of the newest item it displayed, **not**
  the time on its clock. An event written between the fetch and the POST
  therefore stays unread.
- Validation: `seenThrough` is required. A value more than 5 minutes ahead of
  the server's clock is rejected with `400`.
- Response: `204 No Content`.

### 5.3 ProblemDetails

| Case | Status |
|---|---|
| Unauthenticated | `401` |
| Authenticated Member or Viewer | `403` |
| Any API-key credential | `403` (`RejectApiKeyAuthentication`) |
| `pageSize > 200`, `page < 1`, invalid or future `seenThrough` | `400` validation ProblemDetails |

`openapi.yaml` is updated and the TypeScript client regenerated
(`pnpm --dir src/TechInventory.Web run generate:client`). `check:openapi-drift` and `check:client-drift`
cover this.

## 6. Web Client

- **Placement.** `NotificationBell.svelte` goes in the authenticated header,
  left of the user menu: `routes/(authenticated)/+layout.svelte`, in both
  the desktop and PWA header variants. It renders only when the current role
  is Admin. The server still enforces access (§5.2: no client-only
  authorization).
- **Data.** Fetched through the generated client only (§6.5.2), with the
  existing server-state pattern. Refetched on window focus and every 60 s
  while the document is visible. No polling while hidden.
- **Badge.** Hidden at 0; shows `1`–`99`, then `99+`. The button's
  `aria-label` carries the count, e.g. "Notifications, 3 unread"
  (`$lib/i18n` keys; §6.5.12).
- **Dropdown.**
  - Shows the first page, newest first.
  - Each entry reads "‹deviceName› **added** / **removed** via API key
    ‹apiKeyName› · ‹relative time›". MCP entries say "via MCP (‹apiKeyName›)".
  - Unread entries are visually distinct, beyond colour alone (§6.5.6).
  - Each entry links to `/devices/{deviceId}`.
  - Empty state: "No changes from API or MCP yet."
- **Marking seen.** Opening the dropdown posts `seen` with the newest
  displayed `occurredAt`, then invalidates the query.
- **Keyboard and screen readers.** The bell is a `button` with
  `aria-expanded` and `aria-controls`. The list is reachable by Tab, closes
  on Escape, and returns focus to the bell (§6.5.6).
- **No business logic in the component** (§6.5.3). Badge formatting and entry
  text are pure functions in `$lib/notifications/` with unit tests.

## 7. Acceptance Criteria

| # | Criterion |
|---|---|
| AC-1 | A device created through `POST /api/v1/devices` with an `inventory.write` API key produces an `AuditEvent` with `Channel = Api` and that key's selector |
| AC-2 | The same create through an Entra or Local bearer produces `Channel = Ui` and `ApiKeySelector = null` |
| AC-3 | `DELETE /api/v1/devices/{id}` with an API key produces a `Deleted` event with `Channel = Api`. It appears in the feed as `deleted` with the device's name and links to the (disposed) device |
| AC-4 | After AC-1, an Admin's `GET /api/v1/notifications` returns the item with `unread = true`, `unreadCount = 1` and `apiKeyName` set, and contains no selector field |
| AC-5 | `Updated` events (any channel), UI creates and deletes, non-device entities, and pre-migration rows (`Channel = NULL`) never appear |
| AC-6 | `POST /seen` with the newest `occurredAt` makes `unreadCount = 0` for that principal only. A second Admin's count is unaffected |
| AC-7 | An event whose `occurredAt` is later than `seenThrough` remains unread after `POST /seen` |
| AC-8 | `seen` never moves the marker backwards. A future-dated `seenThrough` returns `400` |
| AC-9 | Member or Viewer → `403`; any API key → `403`; unauthenticated → `401`, on both endpoints |
| AC-10 | `pageSize` defaults to 25, `201` returns `400`, ordering is newest first |
| AC-11 | The request-origin resolver maps each row of the §4.2 table correctly, including `Mcp` for an API-key request under `/api/mcp` |
| AC-12 | The bell renders for Admin only. The badge shows `0` (hidden), `5` and `99+` correctly. Opening the dropdown calls `seen` with the newest displayed timestamp. axe-core reports zero violations |
| AC-13 | The migration applies cleanly to a database with existing audit rows. `check:migration-drift` passes |

## 8. Testing Strategy

| Layer | What | Where |
|---|---|---|
| Unit (xUnit) | `AuditEvent` channel/selector invariants; `AuditBehavior` stamping; read-marker monotonicity; `seenThrough` validator | `tests/TechInventory.UnitTests/{Domain,Application}/` |
| Integration (WebApplicationFactory, real SQLite) | AC-1–AC-11, AC-13: real HTTP with API-key, Entra-test and Local bearers; two-Admin isolation for AC-6 | `tests/TechInventory.IntegrationTests/Notifications/` |
| Contract | OpenAPI and generated-client drift | existing `check:openapi-drift`, `check:client-drift` |
| Frontend unit/component (Vitest + Testing Library + axe) | AC-12; badge/entry pure functions; focus and Escape behaviour | `src/TechInventory.Web/src/lib/components/NotificationBell.test.ts`, `src/lib/notifications/*.test.ts` |
| Manual PWA validation | Header layout on narrow PWA viewport; badge after returning from background | `docs/testing/manual-pwa-validation.md`: new M-items |

Tests are deterministic (§7.3). Time comes from the injected clock, never
from wall-clock sleeps, and the 60 s polling is exercised with fake timers.

## 9. Decisions

| # | Decision | Rationale |
|---|---|---|
| D-1 | Admin-only in v1 | §5.7 restricts audit data to Admin. Widening needs an ADR |
| D-2 | `Device` only; `Created` and `Deleted` only | Maintainer scope, 2026-12-16 |
| D-3 | Read marker per user, not per household | Maintainer default, 2026-12-16 |
| D-4 | A bulk API delete of N devices yields N entries (no grouping) | Maintainer default, 2026-12-16. Pagination bounds the payload |
| D-5 | No back-fill: pre-migration rows have `Channel = NULL` and are excluded | Channel can't be recovered from existing rows (§1) |
| D-6 | Polling (focus + 60 s), no push | Single-household scale; avoids new infrastructure |

## 10. Rollout, Compatibility, Operations

- **Wave 1 (API):** domain, migration, resolver, `AuditBehavior` change,
  endpoints, integration tests, OpenAPI.
- **Wave 2 (Web):** generated client, bell component, i18n, component tests,
  manual PWA items.
- **Compatibility:** the migration is additive. `GET /api/v1/audit-events`
  stays unchanged in v1. Exposing `channel` there is a follow-up for F021.
  No change to authentication.
- **Operations:** none. No new configuration, secrets or services.

## 11. References

- `src/TechInventory.Api/Authentication/ApiKeyAuthenticationHandler.cs`
  (`BuildClaims`, `SelectorClaimType`)
- `src/TechInventory.Application/Behaviors/AuditBehavior.cs`
- `src/TechInventory.Application/Devices/Commands/DeleteDeviceCommand.cs`
  (soft delete → `Disposed`)
- `src/TechInventory.Api/Program.cs` (`MapMcp("/api/mcp")`)
- Constitution §2.1, §2.2, §2.4, §2.5, §4.1–4.3, §5.2, §5.7, §6.5.2, §6.5.3,
  §6.5.6, §6.5.12, §7.3

## 12. Revision History

| Version | Date | Author | Changes |
|---|---|---|---|
| 0.1 | 2026-12-16 | Claude (for Brian) | Initial specification from F046 with maintainer defaults D-2–D-4 |
