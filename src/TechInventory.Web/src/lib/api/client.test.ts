import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { localAuth, setApiConfig } from './client';

// F025 break-glass: the local login is the way in when Entra is unreachable, so
// it must never wait on the token provider (which falls through to MSAL).
describe('localAuth.login', () => {
	const fetchMock = vi.fn();
	const neverResolvingTokenProvider = vi.fn(() => new Promise<string | null>(() => {}));

	beforeEach(() => {
		fetchMock.mockResolvedValue(
			new Response(JSON.stringify({ accessToken: 'local-jwt' }), {
				status: 200,
				headers: { 'Content-Type': 'application/json' }
			})
		);
		vi.stubGlobal('fetch', fetchMock);
		setApiConfig({ baseUrl: '', getAuthToken: neverResolvingTokenProvider });
	});

	afterEach(() => {
		vi.unstubAllGlobals();
		fetchMock.mockReset();
		neverResolvingTokenProvider.mockClear();
	});

	it('posts without consulting the token provider, so a hung MSAL cannot block it', async () => {
		const result = await localAuth.login({ username: 'admin', password: 'pw' });

		expect(result).toEqual({ accessToken: 'local-jwt' });
		expect(neverResolvingTokenProvider).not.toHaveBeenCalled();
		const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
		expect(url).toBe('/api/v1/auth/local/login');
		expect((init.headers as Record<string, string>)['Authorization']).toBeUndefined();
	});

	it('still attaches the token to authenticated local-auth calls', async () => {
		setApiConfig({ getAuthToken: async () => 'local-jwt' });
		fetchMock.mockResolvedValue(new Response(null, { status: 204 }));

		await localAuth.changePassword({ currentPassword: 'a', newPassword: 'b' });

		const [, init] = fetchMock.mock.calls[0] as [string, RequestInit];
		expect((init.headers as Record<string, string>)['Authorization']).toBe('Bearer local-jwt');
	});
});
