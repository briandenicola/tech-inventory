# Tasks 008 — Notification Bell

**Spec**: [`spec.md`](spec.md) | **Plan**: [`plan.md`](plan.md)

**Status**: T-001–T-016 implemented on `claude/notification-bell-backlog-179742993021095`; awaiting human review. Manual PWA items M-34/M-35 (T-015) are written but not yet run on a device.

## Wave 1 — API

| Task | Depends | Description & acceptance |
|---|---|---|
| T-001 | — | `AuditChannel` enum; `AuditEvent.Channel` / `ApiKeySelector` with the invariant (spec §4.1). Unit tests in `tests/TechInventory.UnitTests/Domain/AuditEventTests.cs` |
| T-002 | — | `NotificationReadMarker` aggregate with monotonic `AdvanceTo`. Unit tests |
| T-003 | T-001 | `IRequestOriginAccessor`; `SystemRequestOriginAccessor` (Infrastructure default); `HttpContextRequestOriginAccessor` (Api) per spec §4.2. Unit tests for each table row (AC-11) |
| T-004 | T-001, T-003 | `AuditBehavior` stamps channel and selector. `AuditBehaviorTests` updated |
| T-005 | T-001, T-002 | EF configurations, migration (additive; index comment per §4.1), `INotificationRepository` + `NotificationRepository`, DI. `check:migration-drift` passes (AC-13) |
| T-006 | T-005 | `ListNotificationsQuery` and `MarkNotificationsSeenCommand` with validators (page ≥ 1, pageSize 1–200, `seenThrough` required and ≤ now + 5 min) |
| T-007 | T-006 | `NotificationsController` (`GET /api/v1/notifications`, `POST /api/v1/notifications/seen`); Admin + `[RejectApiKeyAuthentication]` |
| T-008 | T-007 | `openapi.yaml` exported; `check:openapi-drift` passes |
| T-009 | T-007 | Integration tests `tests/TechInventory.IntegrationTests/Notifications/`: AC-1–AC-10 against real local-bearer and API-key auth |

## Wave 2 — Web

| Task | Depends | Description & acceptance |
|---|---|---|
| T-010 | T-008 | Regenerate `src/lib/api/generated/types.ts`; `notifications` module in the API client; `check:client-drift` passes |
| T-011 | T-010 | Pure helpers `src/lib/notifications/format.ts` (badge text, entry key) with unit tests |
| T-012 | T-011 | `NotificationBell.svelte` (badge, dropdown, mark-seen with the newest `occurredAt`, focus/Escape, polling on focus + 60 s while visible); i18n keys in `en.json` |
| T-013 | T-012 | Render in `routes/(authenticated)/+layout.svelte` for Admin only |
| T-014 | T-012 | Component tests incl. axe-core zero violations (AC-12) |
| T-015 | T-013 | New manual PWA M-items in `docs/testing/manual-pwa-validation.md` |

## Verification

| Task | Depends | Description & acceptance |
|---|---|---|
| T-016 | all | `task verify` exits 0 |
