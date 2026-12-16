/**
 * Server state for the notification bell (spec 008 §6). Fetching and the
 * mark-seen rule live here, not in the component (constitution §6.5.3).
 */
import { notifications } from '$lib/api/client';
import { newestOccurredAt, type NotificationItem } from './format';

export class NotificationFeed {
	items = $state<NotificationItem[]>([]);
	unreadCount = $state(0);
	loading = $state(false);
	error = $state(false);
	/** True once the first load has finished, successfully or not. */
	loaded = $state(false);

	#inFlight: Promise<void> | null = null;

	/** Loads the first page. Concurrent calls share one request. */
	load(): Promise<void> {
		if (this.#inFlight) return this.#inFlight;

		this.loading = true;
		this.#inFlight = (async () => {
			try {
				const feed = await notifications.list({ page: 1, pageSize: 25 });
				this.items = feed?.items ?? [];
				this.unreadCount = feed?.unreadCount ?? 0;
				this.error = false;
			} catch {
				this.error = true;
			} finally {
				this.loading = false;
				this.loaded = true;
				this.#inFlight = null;
			}
		})();
		return this.#inFlight;
	}

	/**
	 * Marks what is currently displayed as seen, using the newest displayed
	 * `occurredAt` (never the client clock), then reloads.
	 */
	async markDisplayedSeen(): Promise<void> {
		if (this.unreadCount === 0) return;
		const seenThrough = newestOccurredAt(this.items);
		if (!seenThrough) return;

		try {
			await notifications.markSeen({ seenThrough });
		} catch {
			// The badge stays; the next poll retries naturally.
			return;
		}
		await this.load();
	}
}
