import { describe, expect, it } from 'vitest';
import {
	badgeText,
	bellLabel,
	entryHref,
	entrySource,
	entryTitle,
	newestOccurredAt,
	relativeTime,
	type NotificationItem
} from './format';

function item(overrides: Partial<NotificationItem> = {}): NotificationItem {
	return {
		id: 'n1',
		occurredAt: '2026-12-16T13:00:00Z',
		action: 'created',
		channel: 'api',
		deviceId: 'd1',
		deviceName: 'Braun Series 9',
		apiKeyName: 'home-assistant',
		unread: true,
		...overrides
	};
}

describe('notification format helpers (spec 008 §6)', () => {
	it.each([
		[0, null],
		[-1, null],
		[Number.NaN, null],
		[1, '1'],
		[5, '5'],
		[99, '99'],
		[100, '99+']
	])('badgeText(%s) is %s', (count, expected) => {
		expect(badgeText(count)).toBe(expected);
	});

	it('puts the unread count in the bell label only when there is one', () => {
		expect(bellLabel(0)).toBe('Notifications');
		expect(bellLabel(3)).toBe('Notifications, 3 unread');
		expect(bellLabel(250)).toBe('Notifications, 99+ unread');
	});

	it('picks the newest occurredAt regardless of order, ignoring bad values', () => {
		const items = [
			item({ occurredAt: '2026-12-16T13:00:00Z' }),
			item({ occurredAt: '2026-12-16T14:30:00+01:00' }), // 13:30Z, the newest
			item({ occurredAt: 'not-a-date' }),
			item({ occurredAt: undefined })
		];
		expect(newestOccurredAt(items)).toBe('2026-12-16T14:30:00+01:00');
		expect(newestOccurredAt([])).toBeNull();
	});

	it('titles created and deleted entries', () => {
		expect(entryTitle(item())).toBe('Braun Series 9 added');
		expect(entryTitle(item({ action: 'deleted', deviceName: 'Old Router' }))).toBe(
			'Old Router removed'
		);
	});

	it('describes the source with or without a key name', () => {
		expect(entrySource(item())).toBe('via API key home-assistant');
		expect(entrySource(item({ apiKeyName: null }))).toBe('via API key');
		expect(entrySource(item({ channel: 'mcp', apiKeyName: 'agent' }))).toBe('via MCP (agent)');
		expect(entrySource(item({ channel: 'mcp', apiKeyName: '  ' }))).toBe('via MCP');
	});

	it('links to the device page, or nowhere without an id', () => {
		expect(entryHref(item())).toBe('/devices/d1');
		expect(entryHref(item({ deviceId: null }))).toBeNull();
	});

	it('formats relative time against an injected clock', () => {
		const now = new Date('2026-12-16T13:00:00Z');
		expect(relativeTime('2026-12-16T12:58:00Z', now)).toBe('2 minutes ago');
		expect(relativeTime('2026-12-16T10:00:00Z', now)).toBe('3 hours ago');
		expect(relativeTime('2026-12-15T13:00:00Z', now)).toBe('yesterday');
		expect(relativeTime('2026-12-16T12:59:45Z', now)).toBe('now');
		expect(relativeTime(null, now)).toBe('');
		expect(relativeTime('garbage', now)).toBe('');
	});
});
