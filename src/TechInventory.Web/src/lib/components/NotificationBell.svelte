<!--
	NotificationBell.svelte — spec 008 §6.

	Admin-only header bell listing devices created or deleted through an API key
	or MCP. The server enforces Admin access; this component only hides the bell
	for other roles. Polls on window focus and every 60 s while the document is
	visible. Opening the panel marks the displayed entries as seen.
-->
<script lang="ts">
	import { onMount, tick, untrack } from 'svelte';
	import { t } from '$lib/i18n';
	import type { CurrentUser } from '$lib/stores/auth';
	import {
		NOTIFICATION_POLL_INTERVAL_MS,
		badgeText,
		bellLabel,
		entryHref,
		entrySource,
		entryTitle,
		relativeTime
	} from '$lib/notifications/format';
	import { NotificationFeed } from '$lib/notifications/notificationFeed.svelte';

	interface Props {
		currentUser: CurrentUser | null;
		/** Injectable for tests. */
		feed?: NotificationFeed;
		pollIntervalMs?: number;
	}

	let {
		currentUser,
		feed = new NotificationFeed(),
		pollIntervalMs = NOTIFICATION_POLL_INTERVAL_MS
	}: Props = $props();

	const panelId = 'notification-bell-panel';
	const isAdmin = $derived(currentUser?.role === 'Admin');
	const badge = $derived(badgeText(feed.unreadCount));

	let isOpen = $state(false);
	let rootElement = $state<HTMLDivElement | null>(null);
	let triggerElement = $state<HTMLButtonElement | null>(null);
	let panelElement = $state<HTMLDivElement | null>(null);
	let now = $state(new Date());
	/** Viewport y for the panel below `md`, where it is viewport-fixed (see markup). */
	let panelTop = $state(0);

	function refresh() {
		if (!isAdmin) return;
		now = new Date();
		void feed.load();
	}

	// Load as soon as the caller is known to be an Admin. On a cold start the auth
	// store resolves after mount, so a mount-time-only fetch would wait a full poll.
	$effect(() => {
		if (isAdmin) untrack(() => refresh());
	});

	onMount(() => {
		const timer = setInterval(() => {
			if (document.visibilityState === 'visible') refresh();
		}, pollIntervalMs);
		return () => clearInterval(timer);
	});

	async function openPanel() {
		panelTop = (triggerElement?.getBoundingClientRect().bottom ?? 0) + 8;
		isOpen = true;
		now = new Date();
		await tick();
		panelElement?.focus();
		void feed.markDisplayedSeen();
	}

	function closePanel(returnFocus: boolean) {
		if (!isOpen) return;
		isOpen = false;
		if (returnFocus) triggerElement?.focus();
	}

	function toggle() {
		if (isOpen) closePanel(true);
		else void openPanel();
	}

	function handleWindowClick(event: MouseEvent) {
		if (!isOpen || !rootElement) return;
		const target = event.target;
		if (target instanceof Node && !rootElement.contains(target)) closePanel(false);
	}

	function handleWindowKeydown(event: KeyboardEvent) {
		if (event.key === 'Escape' && isOpen) {
			event.stopPropagation();
			closePanel(true);
		}
	}

	function handleVisibilityChange() {
		if (document.visibilityState === 'visible') refresh();
	}
</script>

<svelte:window onclick={handleWindowClick} onkeydown={handleWindowKeydown} onfocus={refresh} />
<svelte:document onvisibilitychange={handleVisibilityChange} />

{#if isAdmin}
	<div class="relative" bind:this={rootElement} data-testid="notification-bell">
		<button
			type="button"
			bind:this={triggerElement}
			onclick={toggle}
			aria-expanded={isOpen}
			aria-controls={panelId}
			aria-label={bellLabel(feed.unreadCount)}
			class="relative inline-flex h-11 w-11 items-center justify-center rounded-full text-neutral-600 transition-colors duration-150 hover:bg-neutral-100 hover:text-neutral-900 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary-500 dark:text-neutral-300 dark:hover:bg-neutral-800 dark:hover:text-neutral-100"
		>
			<svg class="h-5 w-5" fill="none" viewBox="0 0 24 24" stroke="currentColor" aria-hidden="true">
				<path
					stroke-linecap="round"
					stroke-linejoin="round"
					stroke-width="2"
					d="M15 17h5l-1.405-1.405A2.032 2.032 0 0118 14.158V11a6.002 6.002 0 00-4-5.659V5a2 2 0 10-4 0v.341C7.67 6.165 6 8.388 6 11v3.159c0 .538-.214 1.055-.595 1.436L4 17h5m6 0v1a3 3 0 11-6 0v-1m6 0H9"
				/>
			</svg>
			{#if badge}
				<span
					class="absolute -right-0.5 -top-0.5 min-w-5 rounded-full bg-danger-600 px-1 text-center text-xs font-semibold leading-5 text-white"
					aria-hidden="true"
					data-testid="notification-badge"
				>
					{badge}
				</span>
			{/if}
		</button>

		{#if isOpen}
			<div
				id={panelId}
				bind:this={panelElement}
				tabindex="-1"
				role="region"
				aria-label={t('notifications.title')}
				style="z-index: var(--z-popover); --bell-panel-top: {panelTop}px;"
				class="fixed inset-x-4 top-[var(--bell-panel-top)] md:absolute md:inset-x-auto md:right-0 md:top-full md:mt-2 md:w-80 origin-top-right rounded-2xl border border-neutral-200/70 bg-white/95 p-2 shadow-xl backdrop-blur-md focus:outline-none dark:border-neutral-800/70 dark:bg-neutral-950/95"
			>
				<h2
					class="px-3 py-1 text-xs font-semibold uppercase tracking-wider text-neutral-600 dark:text-neutral-400"
				>
					{t('notifications.title')}
				</h2>

				{#if feed.error && feed.items.length === 0}
					<div
						class="flex items-center justify-between gap-2 px-3 py-2 text-sm text-neutral-700 dark:text-neutral-300"
					>
						<span>{t('notifications.loadError')}</span>
						<button
							type="button"
							onclick={() => void feed.load()}
							class="min-h-11 rounded-lg px-3 text-sm font-medium text-primary-700 hover:bg-neutral-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary-500 dark:text-primary-300 dark:hover:bg-neutral-800"
						>
							{t('notifications.retry')}
						</button>
					</div>
				{:else if !feed.loaded}
					<p class="px-3 py-2 text-sm text-neutral-600 dark:text-neutral-400" role="status">
						{t('common.states.loading')}
					</p>
				{:else if feed.items.length === 0}
					<p class="px-3 py-2 text-sm text-neutral-600 dark:text-neutral-400">
						{t('notifications.empty')}
					</p>
				{:else}
					<ul class="max-h-96 overflow-y-auto">
						{#each feed.items as item (item.id)}
							{@const href = entryHref(item)}
							<li>
								<a
									href={href ?? undefined}
									onclick={() => closePanel(false)}
									class="flex min-h-11 items-start gap-2 rounded-xl px-3 py-2 text-sm transition-colors hover:bg-neutral-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary-500 dark:hover:bg-neutral-800"
								>
									<span
										class="mt-1.5 h-2 w-2 shrink-0 rounded-full"
										class:bg-primary-600={item.unread}
										aria-hidden="true"
									></span>
									<span class="min-w-0 flex-1">
										<span
											class="block break-words line-clamp-2 text-neutral-900 dark:text-neutral-100"
											class:font-semibold={item.unread}
										>
											{entryTitle(item)}
											{#if item.unread}<span class="sr-only">
													({t('notifications.unread')})
												</span>{/if}
										</span>
										<span class="block text-xs text-neutral-600 dark:text-neutral-400">
											{entrySource(item)} ·
											<time datetime={item.occurredAt}>{relativeTime(item.occurredAt, now)}</time>
										</span>
									</span>
								</a>
							</li>
						{/each}
					</ul>
				{/if}
			</div>
		{/if}
	</div>
{/if}
