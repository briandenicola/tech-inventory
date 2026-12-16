/**
 * Pure helpers for the notification bell (spec 008 §6). Kept out of the component
 * per constitution §6.5.3 ("no business logic in components").
 */
import type { components } from '$lib/api/generated/types';
import { t } from '$lib/i18n';

export type NotificationItem = components['schemas']['NotificationResponse'];

/** Refetch cadence while the document is visible (spec 008 §6). */
export const NOTIFICATION_POLL_INTERVAL_MS = 60_000;

/** Badge text: hidden at 0, the count up to 99, then "99+". */
export function badgeText(unreadCount: number): string | null {
	if (!Number.isFinite(unreadCount) || unreadCount <= 0) return null;
	return unreadCount > 99 ? '99+' : String(Math.floor(unreadCount));
}

/** Accessible name for the bell button, carrying the unread count. */
export function bellLabel(unreadCount: number): string {
	const text = badgeText(unreadCount);
	return text === null ? t('notifications.bell') : t('notifications.bellUnread', { count: text });
}

/**
 * The newest `occurredAt` among the displayed items: the value sent to
 * `POST /notifications/seen`, so an event that arrives after the fetch stays unread.
 */
export function newestOccurredAt(items: readonly NotificationItem[]): string | null {
	let newest: string | null = null;
	let newestMs = Number.NEGATIVE_INFINITY;
	for (const item of items) {
		if (!item.occurredAt) continue;
		const ms = Date.parse(item.occurredAt);
		if (!Number.isNaN(ms) && ms > newestMs) {
			newestMs = ms;
			newest = item.occurredAt;
		}
	}
	return newest;
}

/** "Braun Series 9 added" / "Old Router removed". */
export function entryTitle(item: NotificationItem): string {
	const device = item.deviceName ?? '';
	return item.action === 'deleted'
		? t('notifications.deleted', { device })
		: t('notifications.created', { device });
}

/** "via API key home-assistant" / "via MCP (agent)". */
export function entrySource(item: NotificationItem): string {
	const key = item.apiKeyName?.trim();
	if (item.channel === 'mcp') {
		return key ? t('notifications.viaMcpKey', { key }) : t('notifications.viaMcp');
	}
	return key ? t('notifications.viaApiKey', { key }) : t('notifications.viaApi');
}

/** Link target for an entry; deletes are soft, so the device page still resolves. */
export function entryHref(item: NotificationItem): string | null {
	return item.deviceId ? `/devices/${encodeURIComponent(item.deviceId)}` : null;
}

const RELATIVE_UNITS: ReadonlyArray<[Intl.RelativeTimeFormatUnit, number]> = [
	['year', 365 * 24 * 60 * 60],
	['month', 30 * 24 * 60 * 60],
	['week', 7 * 24 * 60 * 60],
	['day', 24 * 60 * 60],
	['hour', 60 * 60],
	['minute', 60]
];

/** "2 minutes ago" etc., relative to `now`. Under a minute reads as "now". */
export function relativeTime(
	occurredAt: string | null | undefined,
	now: Date = new Date(),
	locale = 'en'
): string {
	if (!occurredAt) return '';
	const then = Date.parse(occurredAt);
	if (Number.isNaN(then)) return '';

	const formatter = new Intl.RelativeTimeFormat(locale, { numeric: 'auto' });
	const seconds = Math.round((then - now.getTime()) / 1000);
	for (const [unit, size] of RELATIVE_UNITS) {
		if (Math.abs(seconds) >= size) {
			return formatter.format(Math.round(seconds / size), unit);
		}
	}
	return formatter.format(0, 'second');
}
