<script lang="ts">
	import { page } from '$app/stores';
	import { suppressSilentSso } from '$lib/auth';
	import { authStore, clearAuth } from '$lib/stores/auth';
	import { msalInstance } from '$lib/auth/msal';
	import { ensureMsalInitialized } from '$lib/auth/msal';
	import { t } from '$lib/i18n';
	import { goto, invalidateAll } from '$app/navigation';
	import PullToRefresh from '$lib/components/PullToRefresh.svelte';
	import ToastContainer from '$lib/components/ToastContainer.svelte';
	import AppBottomNav from '$lib/components/AppBottomNav.svelte';
	import AppMenuPopover from '$lib/components/AppMenuPopover.svelte';
	import { displayMode } from '$lib/stores/displayMode.svelte';
	import { activeDeviceCreate } from '$lib/stores/deviceCreate';
	import { headerZIndexToken } from '$lib/utils/headerStacking';
	import {
		clearReferenceData,
		fetchReferenceData,
		referenceDataStore
	} from '$lib/stores/referenceData';
	import { activePullToRefresh } from '$lib/stores/pullToRefresh';
	import {
		getVisibleNavItems,
		isNavItemActive,
		primaryNavItems
	} from '$lib/navigation/appNav';
	import AppDesktopConfigMenu from '$lib/components/AppDesktopConfigMenu.svelte';
	import NotificationBell from '$lib/components/NotificationBell.svelte';
	import { navIconPaths } from '$lib/navigation/navIcons';

	let { children } = $props();

	// T13: App shell — header + nav + footer
	// Per Spec §4.4, §6.1, J13
	// Role-aware nav: Admin link visible only to Admin role
	// D-137: Apple-elegant aesthetic — generous padding, larger labels,
	// real Admin dropdown (replaces previous route-toggle button), 44px+
	// touch targets, pill-style active state.

	let popoverOpen = $state(false);
	let userMenuOpen = $state(false);
	let isSigningOut = $state(false);
	let userMenuTrigger = $state<HTMLButtonElement | undefined>(undefined);

	// Derive auth state from store
	const currentUser = $derived($authStore.currentUser);
	const currentRole = $derived(currentUser?.role ?? null);
	const settingsActive = $derived($page.url.pathname.startsWith('/settings'));
	const visiblePrimaryNavItems = $derived(getVisibleNavItems(primaryNavItems, currentRole));
	const pageRefreshHandler = $derived.by(() => {
		const registration = $activePullToRefresh;
		return registration?.routePath === $page.url.pathname ? registration.onRefresh : invalidateAll;
	});

	// F045 §5.2: Add lives in the bottom nav, but the create-device modal state
	// lives on the devices page. When registered (i.e. the user is on
	// /devices), call the handler directly; otherwise navigate to
	// /devices?add=1, which the devices page interprets as "open the create
	// modal on mount" and then strips the param.
	function handleAdd() {
		const registration = $activeDeviceCreate;
		if (registration?.routePath === $page.url.pathname) {
			registration.onOpenCreate();
			return;
		}
		void goto('/devices?add=1');
	}

	// T09 + J3: Sign out — branch on auth method.
	// Local (F025) sessions live in sessionStorage and have no Entra session
	// to terminate; calling msalInstance.logoutRedirect would kick the user
	// out of their unrelated Entra account. Entra sessions still go through
	// MSAL so the IdP session + cookies are cleared.
	async function handleSignOut() {
		const authMethod = $authStore.authMethod;
		isSigningOut = true;
		suppressSilentSso();
		clearAuth();
		clearReferenceData();

		if (authMethod === 'local') {
			await goto('/auth/login');
			return;
		}

		try {
			await ensureMsalInitialized();
			const account = msalInstance.getActiveAccount() ?? msalInstance.getAllAccounts()[0] ?? undefined;
			await msalInstance.logoutRedirect({
				account,
				postLogoutRedirectUri: window.location.origin
			});
		} catch (error) {
			console.error('[auth] Sign-out failed:', error);
			try {
				await msalInstance.clearCache();
				msalInstance.setActiveAccount(null);
			} catch (cacheError) {
				console.error('[auth] Failed to clear MSAL cache after sign-out:', cacheError);
			}
			// Fallback: navigate to login even if MSAL logout fails
			await goto('/auth/login');
		}
	}

	// Close menus when route changes
	$effect(() => {
		// eslint-disable-next-line @typescript-eslint/no-unused-expressions
		$page.url.pathname; // Trigger effect on route change
		userMenuOpen = false;
	});

	// Client-side backstop for fresh loads into protected routes: the load
	// function lets the shell render while the root auth bootstrap is still
	// resolving, so redirect once loading finishes if no session survived.
	$effect(() => {
		const state = $authStore;
		if (isSigningOut || state.isLoading) {
			return;
		}
		if (!state.isAuthenticated || !state.currentUser) {
			goto('/auth/login');
		}
	});

	// Hydrate reference data (brands, categories, owners, locations, networks)
	// once per authenticated session so any page (edit, new, table lookups)
	// can render its dropdowns and name lookups without a hard refresh dance.
	let refDataHydrated = false;
	$effect(() => {
		if (!currentUser || refDataHydrated) return;
		const snapshot = $referenceDataStore;
		if (
			snapshot.brands.length === 0 &&
			snapshot.categories.length === 0 &&
			snapshot.owners.length === 0 &&
			snapshot.locations.length === 0 &&
			snapshot.networks.length === 0 &&
			snapshot.tags.length === 0
		) {
			refDataHydrated = true;
			void fetchReferenceData();
		} else {
			refDataHydrated = true;
		}
	});

	// User dropdown: close on outside-click + Escape
	function handleUserMenuKeydown(e: KeyboardEvent) {
		if (e.key === 'Escape' && userMenuOpen) {
			userMenuOpen = false;
			userMenuTrigger?.focus();
		}
	}

	function handleDocumentClick(e: MouseEvent) {
		if (!userMenuOpen) return;
		const target = e.target as Node | null;
		if (target && userMenuTrigger && !userMenuTrigger.parentElement?.contains(target)) {
			userMenuOpen = false;
		}
	}
</script>

<svelte:window onkeydown={handleUserMenuKeydown} onclick={handleDocumentClick} />

<div class="flex min-h-screen flex-col bg-neutral-50 dark:bg-neutral-900">
	<!-- Header -->
	<header
		class="sticky top-0 border-b border-neutral-200 bg-white dark:border-neutral-800 dark:bg-neutral-950"
		style="z-index: {headerZIndexToken(popoverOpen)};"
	>
		<div class="mx-auto flex max-w-7xl items-center px-4 py-4 sm:px-6 lg:px-8">
			<!-- Left: Logo + App Name -->
			<a href="/devices" class="flex flex-shrink-0 items-center gap-3 rounded-full px-1 py-1 outline-none focus-visible:ring-2 focus-visible:ring-primary-500">
				<img src="/icons/icon.svg" alt={t('app.title')} class="h-9 w-9" />
				<span class="text-lg font-semibold tracking-tight text-neutral-900 dark:text-neutral-50">
					{t('app.title')}
				</span>
			</a>

			<!--
				#134: Desktop primary nav — horizontal links directly in the header
				at md+ breakpoints. Mobile/PWA uses AppMenuPopover (hamburger).
				The regression-watch comment ("do not restore desktop nav") is
				superseded by issues #134 and #144.
			-->
			<nav class="hidden md:flex flex-1 items-center gap-1 px-6" aria-label={t('navigation.primary')}>
				{#each visiblePrimaryNavItems as item (item.href)}
					{@const active = isNavItemActive($page.url.pathname, item)}
					{@const iconPath = navIconPaths[item.href]}
					<a
						href={item.href}
						aria-current={active ? 'page' : undefined}
						class="flex items-center gap-1.5 rounded-lg px-3 py-2 text-sm font-medium transition-colors duration-150"
						class:bg-primary-50={active}
						class:text-primary-700={active}
						class:dark:bg-primary-900={active}
						class:dark:text-primary-200={active}
						class:text-neutral-600={!active}
						class:hover:bg-neutral-100={!active}
						class:hover:text-neutral-900={!active}
						class:dark:text-neutral-400={!active}
						class:dark:hover:bg-neutral-800={!active}
						class:dark:hover:text-neutral-100={!active}
					>
						{#if iconPath}
							<svg class="h-4 w-4 shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor" aria-hidden="true">
								<path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d={iconPath} />
							</svg>
						{/if}
						{t(item.labelKey)}
					</a>
				{/each}

				<!--
					Sits at the end of the primary row rather than in the right-hand
					cluster, and renders as a nav item like its neighbours. Admin-only, so
					it simply does not render for Member/Viewer — the row ends at Audit Log.
				-->
				<AppDesktopConfigMenu pathname={$page.url.pathname} {currentUser} />
			</nav>

			<!-- Right cluster: config menu + user menu + mobile hamburger -->
			<div class="ml-auto flex flex-shrink-0 items-center gap-2">

			<!-- Spec 008: Admin-only bell for devices created/deleted via API key or MCP. -->
			<NotificationBell {currentUser} />

			<!-- Desktop user menu — account-scoped only: Settings + Sign Out (#134) -->
			<div class="relative hidden md:block">
				{#if currentUser}
					<button
						type="button"
						bind:this={userMenuTrigger}
						onclick={() => (userMenuOpen = !userMenuOpen)}
						aria-haspopup="menu"
						aria-expanded={userMenuOpen}
						aria-label={t('header.userMenu')}
						class="inline-flex min-h-11 items-center gap-2 rounded-full bg-neutral-100 px-3 py-1.5 text-neutral-900 transition-colors duration-150 hover:bg-neutral-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary-500 dark:bg-neutral-800 dark:text-neutral-100 dark:hover:bg-neutral-700"
					>
						<span class="text-sm font-medium">
							{currentUser.displayName}
						</span>
						<span
							class="rounded-full px-2 py-0.5 text-xs font-medium"
							class:bg-primary-100={currentUser.role === 'Admin'}
							class:text-primary-700={currentUser.role === 'Admin'}
							class:dark:bg-primary-900={currentUser.role === 'Admin'}
							class:dark:text-primary-300={currentUser.role === 'Admin'}
							class:bg-success-100={currentUser.role === 'Member'}
							class:text-success-700={currentUser.role === 'Member'}
							class:dark:bg-success-900={currentUser.role === 'Member'}
							class:dark:text-success-300={currentUser.role === 'Member'}
							class:bg-neutral-200={currentUser.role === 'Viewer'}
							class:text-neutral-700={currentUser.role === 'Viewer'}
							class:dark:bg-neutral-700={currentUser.role === 'Viewer'}
							class:dark:text-neutral-300={currentUser.role === 'Viewer'}
						>
							{currentUser.role}
						</span>
						<svg
							class="h-4 w-4 transition-transform duration-150"
							class:rotate-180={userMenuOpen}
							fill="none"
							viewBox="0 0 24 24"
							stroke="currentColor"
							aria-hidden="true"
						>
							<path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M19 9l-7 7-7-7" />
						</svg>
					</button>

					{#if userMenuOpen}
						<div
							class="absolute right-0 mt-2 w-44 origin-top-right rounded-2xl border border-neutral-200/70 bg-white/95 p-2 shadow-xl backdrop-blur-md dark:border-neutral-800/70 dark:bg-neutral-950/95"
							role="menu"
							aria-label={t('header.userMenu')}
						>
							<a
								href="/settings"
								role="menuitem"
								onclick={() => (userMenuOpen = false)}
								class="flex min-h-11 items-center rounded-xl px-3 py-1.5 text-sm font-medium transition-colors duration-150"
								class:bg-primary-50={settingsActive}
								class:text-primary-700={settingsActive}
								class:dark:bg-primary-900={settingsActive}
								class:dark:text-primary-200={settingsActive}
								class:text-neutral-700={!settingsActive}
								class:hover:bg-neutral-100={!settingsActive}
								class:dark:text-neutral-300={!settingsActive}
								class:dark:hover:bg-neutral-800={!settingsActive}
							>
								{t('navigation.settings')}
							</a>
							<button
								type="button"
								role="menuitem"
								onclick={handleSignOut}
								class="flex min-h-11 w-full items-center rounded-xl px-3 py-1.5 text-left text-sm font-medium text-neutral-700 transition-colors duration-150 hover:bg-neutral-100 dark:text-neutral-300 dark:hover:bg-neutral-800"
							>
								{t('auth.signOut.button')}
							</button>
						</div>
					{/if}
				{/if}
			</div>

			<!-- F045 §5.3/§5.7: compact anchored popover — mobile only (md:hidden). -->
			<AppMenuPopover
				pathname={$page.url.pathname}
				{currentUser}
				onSignOut={handleSignOut}
				onOpenChange={(open) => (popoverOpen = open)}
			/>
			</div>
		</div>
	</header>

	<!-- Main Content Area -->
	<!--
		F045 §5.2 / #143: When in PWA mode, the fixed bottom nav bar is
		3.5rem tall + env(safe-area-inset-bottom). We add matching padding
		here so the last device row scrolls fully above the bar.
		pt-8 / pb-8 are preserved for non-PWA; only bottom padding is
		overridden in PWA mode via the inline style.
	-->
	<main
		class="mx-auto w-full max-w-7xl flex-1 px-4 pt-8 sm:px-6 lg:px-8"
		class:pb-8={!displayMode.isPwa}
		style={displayMode.isPwa
			? 'padding-bottom: calc(3.5rem + env(safe-area-inset-bottom, 0px) + 2rem)'
			: ''}
		id="main-content"
	>
		<PullToRefresh onRefresh={pageRefreshHandler}>
			{@render children()}
		</PullToRefresh>
	</main>

	<!--
		F045 §5.6/§5.7: bottom navigation — sibling of `<main>`, never a
		descendant of `PullToRefresh` (which animates `transform` and would
		become an unwanted `position: fixed` containing block for this element;
		see PullToRefresh.containing-block.test.ts for the exact failure mode).
	-->
	{#if displayMode.isPwa}
		<AppBottomNav pathname={$page.url.pathname} {currentUser} onAdd={handleAdd} />
	{/if}

	<!-- Footer (F045 §5.7: hidden in app mode — version/GitHub links belong in
		 Settings on a phone, and the footer otherwise sits behind the nav pill). -->
	{#if !displayMode.isPwa}
		<footer class="border-t border-neutral-200/70 bg-white px-4 py-6 dark:border-neutral-800/70 dark:bg-neutral-950">
			<div class="mx-auto flex max-w-7xl flex-col items-center justify-between gap-4 text-sm text-neutral-600 dark:text-neutral-400 sm:flex-row">
				<div class="flex items-center gap-4">
					<span>{t('footer.version', { version: '1.0.0' })}</span>
				</div>
				<a
					href="https://github.com/briandenicola/tech-inventory"
					target="_blank"
					rel="noopener noreferrer"
					class="rounded-full px-2 py-1 hover:text-primary-600 dark:hover:text-primary-400"
				>
					{t('footer.github')}
				</a>
			</div>
		</footer>
	{/if}

	<!-- Toast notifications (fixed top-right, z-50) -->
	<ToastContainer />
</div>
