/**
 * NotificationBell component tests — spec 008 §6 / AC-12.
 *
 * Covers: Admin-only rendering, badge text (hidden / count / 99+), accessible
 * label, open → mark-seen with the newest displayed occurredAt, no mark-seen
 * when nothing is unread, entry links, empty and error states, Escape and
 * outside-click closing, 60 s polling, and axe cleanliness.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/svelte';
import userEvent from '@testing-library/user-event';
import { axe } from 'vitest-axe';
import type { CurrentUser } from '$lib/stores/auth';

const mocks = vi.hoisted(() => ({
	list: vi.fn(),
	markSeen: vi.fn()
}));

vi.mock('$lib/api/client', () => ({
	notifications: {
		list: mocks.list,
		markSeen: mocks.markSeen
	}
}));

import NotificationBell from './NotificationBell.svelte';

function makeUser(role: CurrentUser['role']): CurrentUser {
	return { id: 'user-1', entraObjectId: null, displayName: 'Test User', role };
}

const shaver = {
	id: 'n2',
	occurredAt: '2026-12-16T13:05:00Z',
	action: 'created',
	channel: 'api',
	deviceId: 'd2',
	deviceName: 'Braun Series 9 Pro Electric Shaver',
	apiKeyName: 'home-assistant',
	unread: true
};

const router = {
	id: 'n1',
	occurredAt: '2026-12-16T12:00:00Z',
	action: 'deleted',
	channel: 'mcp',
	deviceId: 'd1',
	deviceName: 'Old Router',
	apiKeyName: 'agent',
	unread: false
};

function feed(items: unknown[], unreadCount: number) {
	return { items, unreadCount, lastSeenAt: null, totalCount: items.length, page: 1, pageSize: 25 };
}

describe('NotificationBell', () => {
	beforeEach(() => {
		mocks.list.mockReset();
		mocks.markSeen.mockReset();
		mocks.list.mockResolvedValue(feed([shaver, router], 1));
		mocks.markSeen.mockResolvedValue(undefined);
	});

	afterEach(() => {
		vi.useRealTimers();
	});

	it.each(['Member', 'Viewer'] as const)('renders nothing and fetches nothing for %s', (role) => {
		render(NotificationBell, { props: { currentUser: makeUser(role) } });

		expect(screen.queryByTestId('notification-bell')).not.toBeInTheDocument();
		expect(mocks.list).not.toHaveBeenCalled();
	});

	it('loads as soon as the user resolves to Admin after mount (cold start)', async () => {
		// Regression: the auth store resolves after the layout mounts, so a
		// mount-only fetch left the badge empty until the first 60 s poll.
		const { rerender } = render(NotificationBell, { props: { currentUser: null } });
		expect(mocks.list).not.toHaveBeenCalled();

		await rerender({ currentUser: makeUser('Admin') });

		expect(await screen.findByTestId('notification-badge')).toHaveTextContent('1');
		expect(mocks.list).toHaveBeenCalledTimes(1);
	});

	it('shows a loading state until the first response arrives', async () => {
		let resolve: (value: unknown) => void = () => {};
		mocks.list.mockReturnValueOnce(new Promise((r) => (resolve = r)));
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });

		await user.click(screen.getByRole('button', { name: 'Notifications' }));
		expect(screen.getByRole('status')).toHaveTextContent('Loading…');

		resolve(feed([shaver], 1));
		expect(await screen.findByText('Braun Series 9 Pro Electric Shaver added')).toBeInTheDocument();
	});

	it('loads on mount and shows the unread count in the badge and the label', async () => {
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });

		const trigger = await screen.findByRole('button', { name: 'Notifications, 1 unread' });
		expect(trigger).toHaveAttribute('aria-expanded', 'false');
		expect(screen.getByTestId('notification-badge')).toHaveTextContent('1');
		expect(mocks.list).toHaveBeenCalledWith({ page: 1, pageSize: 25 });
	});

	it('hides the badge at zero and caps it at 99+', async () => {
		mocks.list.mockResolvedValueOnce(feed([router], 0));
		const { unmount } = render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await waitFor(() => expect(mocks.list).toHaveBeenCalled());
		expect(screen.getByRole('button', { name: 'Notifications' })).toBeInTheDocument();
		expect(screen.queryByTestId('notification-badge')).not.toBeInTheDocument();
		unmount();

		mocks.list.mockResolvedValueOnce(feed([shaver], 100));
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		expect(await screen.findByTestId('notification-badge')).toHaveTextContent('99+');
	});

	it('opens the panel, lists entries with links, and marks the newest displayed entry as seen', async () => {
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		const trigger = await screen.findByRole('button', { name: 'Notifications, 1 unread' });

		mocks.list.mockResolvedValue(feed([{ ...shaver, unread: false }, router], 0));
		await user.click(trigger);

		expect(trigger).toHaveAttribute('aria-expanded', 'true');
		const panel = screen.getByRole('region', { name: 'Changes from API and MCP' });
		expect(panel).toHaveFocus();
		const links = within(panel).getAllByRole('link');
		expect(links[0]).toHaveAttribute('href', '/devices/d2');
		expect(links[0]).toHaveTextContent('Braun Series 9 Pro Electric Shaver added');
		expect(links[0]).toHaveTextContent('via API key home-assistant');
		expect(links[1]).toHaveTextContent('Old Router removed');
		expect(links[1]).toHaveTextContent('via MCP (agent)');

		await waitFor(() =>
			expect(mocks.markSeen).toHaveBeenCalledWith({ seenThrough: '2026-12-16T13:05:00Z' })
		);
		await waitFor(() =>
			expect(screen.getByRole('button', { name: 'Notifications' })).toBeInTheDocument()
		);
	});

	it('does not call mark-seen when nothing is unread', async () => {
		mocks.list.mockResolvedValue(feed([router], 0));
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await waitFor(() => expect(mocks.list).toHaveBeenCalled());

		await user.click(screen.getByRole('button', { name: 'Notifications' }));

		expect(mocks.markSeen).not.toHaveBeenCalled();
	});

	it('shows the empty state', async () => {
		mocks.list.mockResolvedValue(feed([], 0));
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await waitFor(() => expect(mocks.list).toHaveBeenCalled());

		await user.click(screen.getByRole('button', { name: 'Notifications' }));

		expect(await screen.findByText('No changes from API or MCP yet.')).toBeInTheDocument();
	});

	it('shows an error with a working retry', async () => {
		mocks.list.mockRejectedValueOnce(new Error('offline'));
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await waitFor(() => expect(mocks.list).toHaveBeenCalledTimes(1));

		await user.click(screen.getByRole('button', { name: 'Notifications' }));
		expect(await screen.findByText("Couldn't load notifications.")).toBeInTheDocument();

		await user.click(screen.getByRole('button', { name: 'Try again' }));

		expect(await screen.findByText('Braun Series 9 Pro Electric Shaver added')).toBeInTheDocument();
	});

	it('closes on Escape and returns focus to the bell', async () => {
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		const trigger = await screen.findByRole('button', { name: /Notifications/ });

		await user.click(trigger);
		await user.keyboard('{Escape}');

		expect(screen.queryByRole('region')).not.toBeInTheDocument();
		expect(screen.getByRole('button', { name: /Notifications/ })).toHaveFocus();
	});

	it('closes on an outside click', async () => {
		const user = userEvent.setup();
		render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await user.click(await screen.findByRole('button', { name: /Notifications/ }));

		await user.click(document.body);

		expect(screen.queryByRole('region')).not.toBeInTheDocument();
	});

	it('polls every interval while the document is visible', async () => {
		vi.useFakeTimers();
		render(NotificationBell, { props: { currentUser: makeUser('Admin'), pollIntervalMs: 60_000 } });
		await vi.waitFor(() => expect(mocks.list).toHaveBeenCalledTimes(1));

		await vi.advanceTimersByTimeAsync(60_000);

		expect(mocks.list).toHaveBeenCalledTimes(2);
	});

	it('has no axe violations closed or open', async () => {
		const user = userEvent.setup();
		const { container } = render(NotificationBell, { props: { currentUser: makeUser('Admin') } });
		await screen.findByRole('button', { name: /Notifications/ });
		expect(await axe(container)).toHaveNoViolations();

		await user.click(screen.getByRole('button', { name: /Notifications/ }));
		await screen.findByText('Braun Series 9 Pro Electric Shaver added');
		expect(await axe(container)).toHaveNoViolations();
	});
});
