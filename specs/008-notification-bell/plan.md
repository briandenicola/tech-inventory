# Plan 008 — Notification Bell

**Spec**: [`spec.md`](spec.md) | **Backlog**: [`../_backlog/F046-notification-bell.md`](../_backlog/F046-notification-bell.md)
**Status**: Implementation in progress

---

## 1. Clean Architecture Placement

| Layer | Artifact | Path | Purpose |
|---|---|---|---|
| Domain | `AuditChannel` enum | `src/TechInventory.Domain/Enums/AuditChannel.cs` | `Ui=1, Api=2, Mcp=3, System=4` |
| Domain | `AuditEvent.Channel`, `AuditEvent.ApiKeySelector` | `src/TechInventory.Domain/Entities/AuditEvent.cs` | Optional trailing constructor parameters, so existing callers compile unchanged. Invariant: a selector is present iff the channel is `Api` or `Mcp` |
| Domain | `NotificationReadMarker` aggregate | `src/TechInventory.Domain/Entities/NotificationReadMarker.cs` | `PrincipalId` (≤256) + `LastSeenAt`. `AdvanceTo(t)` is monotonic |
| Application | `IRequestOriginAccessor` + `RequestOrigin` | `src/TechInventory.Application/Abstractions/Services/IRequestOriginAccessor.cs` | Channel + selector for the current request, with no HTTP types |
| Application | `AuditBehavior` change | `src/TechInventory.Application/Behaviors/AuditBehavior.cs` | Stamps channel/selector on every entry |
| Application | `INotificationRepository` | `src/TechInventory.Application/Abstractions/Repositories/INotificationRepository.cs` | Feed read model + marker get/add |
| Application | `ListNotificationsQuery`, `MarkNotificationsSeenCommand` (+ validators) | `src/TechInventory.Application/Notifications/{Queries,Commands}/` | MediatR handlers; `TimeProvider` for the future-timestamp rule |
| Infrastructure | `SystemRequestOriginAccessor` | `src/TechInventory.Infrastructure/Services/SystemRequestOriginAccessor.cs` | Default outside HTTP (`System`) |
| Infrastructure | Configurations, `NotificationRepository`, migration `AddAuditEventChannelAndNotificationReadMarkers` | `src/TechInventory.Infrastructure/Persistence/**` | Additive migration; index on `(Channel, EntityType, Action)`; unique `PrincipalId` |
| Api | `HttpContextRequestOriginAccessor` | `src/TechInventory.Api/Authentication/HttpContextRequestOriginAccessor.cs` | Spec §4.2 resolution table |
| Api | `NotificationsController` | `src/TechInventory.Api/Controllers/NotificationsController.cs` | Thin; Admin policy + `[RejectApiKeyAuthentication]` |
| Contract | `openapi.yaml`, generated TS types | repo root, `src/TechInventory.Web/src/lib/api/generated/` | Regenerated through `openapi:export` and `generate:client` |
| Web | `notifications` client module, pure helpers, `NotificationBell.svelte`, layout wiring, i18n | `src/TechInventory.Web/src/lib/**`, `routes/(authenticated)/+layout.svelte` | Admin-only render; focus + 60 s polling |

## 2. Dependency Ordering

1. Domain (enum, `AuditEvent` fields, marker).
2. Application abstractions → `AuditBehavior` → notifications handlers.
3. Infrastructure: configurations → migration → repository → DI.
4. Api: origin accessor → controller → OpenAPI export.
5. Web: client regeneration → helpers → component → layout → i18n.
6. Tests at each layer; `task verify`.

## 3. Key Integration Points

- **Channel stamping.** `AuditBehavior` is the only `AuditEvent` writer, so
  stamping there covers every `IAuditable` command. `AuditSaveChangesInterceptor`
  is not touched.
- **SQLite and `DateTimeOffset`.** The SQLite provider can't translate
  `DateTimeOffset` ordering or comparison (see the comment in
  `ApiKeyRepository.CountActiveByPrincipalAsync`). The feed therefore filters on
  `Channel`/`EntityType`/`Action` in SQL (served by the new index), and then
  orders, compares with the marker and pages in memory. This is the same
  pattern `AuditEventRepository.ListAsync` already uses. Device and key names
  come from two batched `IN (...)` lookups, never a per-row query.
- **Device creates.** Creates record `EntityId = device.Id`. Deletes are soft
  (`Status = Disposed`), so the device-name lookup always finds the row.
- **MCP.** `/api/mcp` is mapped with `MapMcp`. The accessor checks
  `Request.Path.StartsWithSegments("/api/mcp")`.

## 4. Configuration

None.

## 5. Risk Register

| Risk | Mitigation |
|---|---|
| Loading every matching audit row into memory | Only `Device` × `{Created, Deleted}` × `{Api, Mcp}` rows match. Single-household volume. Revisit if the table grows past ~10⁴ matching rows |
| A new constructor parameter on `AuditEvent` breaks callers | Optional trailing parameters; existing tests stay green |
| Clock skew between client and server on `seen` | The client sends the server-issued `occurredAt`; future timestamps are rejected beyond a 5-minute tolerance |

## 6. References

Spec §4–§6; constitution §2.2, §2.4, §4.1–4.3, §5.2, §5.7, §6.5.2–6.5.6, §7.3.
