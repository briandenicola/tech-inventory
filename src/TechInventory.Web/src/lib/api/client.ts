/**
 * API Client — Typed fetch wrapper for Tech Inventory API
 * 
 * Constitution §6.5.2: "TypeScript API client generated from OpenAPI — no hand-written fetch calls"
 * Spec §4.2: Wrapper configures base URL + auth headers; ready for MSAL token injection (T05)
 */

import type { paths, components } from './generated/types';
import type {
	EraReportResponse,
	MergeEntityRequest,
	MergeEntityResponse,
	SummaryReportResponse,
	TimelineReportParams,
	TimelineReportResponse,
	WarrantyReportResponse
} from './types';

interface BlobDownloadResult {
	blob: Blob;
	fileName: string | null;
	contentType: string | null;
}

/**
 * Type helpers to extract request/response types from OpenAPI paths
 */
type GetResponse<T> = T extends { get: { responses: { 200: { content: infer C } } } }
	? C extends { 'application/json': infer R }
		? R
		: never
	: never;

type PostRequestBody<T> = T extends { post: { requestBody?: infer B } }
	? B extends { content: { 'application/json': infer R } }
		? R
		: B extends { content: { 'multipart/form-data': unknown } }
			? FormData
			: never
	: never;

type PostResponse<T> = T extends { post: { responses: { 201: { content: infer C } } } }
	? C extends { 'application/json': infer R }
		? R
		: never
	: T extends { post: { responses: { 200: { content: infer C } } } }
		? C extends { 'application/json': infer R }
			? R
			: never
		: never;

type PutRequestBody<T> = T extends { put: { requestBody?: infer B } }
	? B extends { content: { 'application/json': infer R } }
		? R
		: never
	: never;

type PutResponse<T> = T extends { put: { responses: { 200: { content: infer C } } } }
	? C extends { 'application/json': infer R }
		? R
		: never
	: never;

/**
 * ProblemDetails error from API (RFC 7807)
 */
export class ApiError extends Error {
	constructor(
		public status: number,
		public title: string,
		public detail?: string,
		public instance?: string,
		public errors?: Record<string, string[]>
	) {
		// A blank-but-present `detail` (whitespace, or an empty string from a
		// ProblemDetails body) must not tack a dangling `": "` onto the message.
		const trimmedDetail = detail?.trim();
		super(trimmedDetail ? `${title}: ${trimmedDetail}` : title);
		this.name = 'ApiError';
	}
}

/**
 * API client configuration
 */
interface ApiClientConfig {
	baseUrl?: string;
	getAuthToken?: () => Promise<string | null>;
}

/**
 * D-134: production builds should use a relative base URL so Hudson's
 * same-origin web-container proxy can forward `/api/*` to the API service.
 * Development stays on localhost:8080 unless VITE_API_BASE_URL overrides it.
 */
const DEFAULT_BASE_URL =
	import.meta.env.VITE_API_BASE_URL ||
	(import.meta.env.DEV ? 'http://localhost:8080' : '');

/**
 * Global client config (can be overridden by setApiConfig)
 */
let clientConfig: ApiClientConfig = {
	baseUrl: DEFAULT_BASE_URL
};

/**
 * Set API client configuration (e.g., for wiring MSAL token provider in T05)
 */
export function setApiConfig(config: Partial<ApiClientConfig>): void {
	clientConfig = { ...clientConfig, ...config };
}

/**
 * Typed fetch helper
 */
async function apiFetch<TResponse>(
	path: string,
	options: RequestInit = {},
	{ anonymous = false }: { anonymous?: boolean } = {}
): Promise<TResponse> {
	const url = `${clientConfig.baseUrl}${path}`;
	// FormData uploads must NOT carry an explicit Content-Type — the browser
	// generates `multipart/form-data; boundary=...` and any manual value (incl.
	// the default `application/json` below) bypasses that, causing a 415 from
	// endpoints decorated with [Consumes("multipart/form-data")].
	const isFormDataBody = typeof FormData !== 'undefined' && options.body instanceof FormData;
	const headers: Record<string, string> = {
		...(isFormDataBody ? {} : { 'Content-Type': 'application/json' }),
		...(options.headers as Record<string, string> | undefined)
	};

	// T05: Inject auth header (Bearer token) from MSAL.js before every API call
	// Anonymous endpoints skip the token provider entirely: with no local token it
	// falls through to MSAL, whose silent SSO waits on Entra. For the break-glass
	// local login that wait is exactly the outage the fallback exists for.
	if (clientConfig.getAuthToken && !anonymous) {
		const token = await clientConfig.getAuthToken();
		if (token) {
			headers['Authorization'] = `Bearer ${token}`;
		}
		// If no token (user not signed in), proceed without auth header
		// Round 2 route guard (T12) will redirect unauthenticated users before protected API calls
	}

	const response = await fetch(url, {
		...options,
		headers
	});

	if (!response.ok) {
		// Parse ProblemDetails error (RFC 7807)
		let errorBody: unknown;
		try {
			errorBody = await response.json();
		} catch {
			throw new ApiError(
				response.status,
				response.statusText,
				undefined,
				url
			);
		}

		const problem = errorBody as {
			title?: string;
			detail?: string;
			status?: number;
			instance?: string;
			errors?: Record<string, string[]>;
		};

		throw new ApiError(
			problem.status ?? response.status,
			problem.title ?? response.statusText,
			problem.detail,
			problem.instance,
			problem.errors
		);
	}

	// Handle 204 No Content
	if (response.status === 204) {
		return undefined as TResponse;
	}

	return response.json();
}

function parseContentDispositionFileName(headerValue: string | null): string | null {
	if (!headerValue) {
		return null;
	}

	const utf8Match = headerValue.match(/filename\*\s*=\s*UTF-8''([^;]+)/i);
	if (utf8Match?.[1]) {
		try {
			return decodeURIComponent(utf8Match[1].trim().replace(/^"|"$/g, ''));
		} catch {
			return utf8Match[1].trim().replace(/^"|"$/g, '');
		}
	}

	const fileNameMatch = headerValue.match(/filename\s*=\s*"?([^";]+)"?/i);
	return fileNameMatch?.[1]?.trim() ?? null;
}

async function apiFetchBlob(
	path: string,
	options: RequestInit = {}
): Promise<BlobDownloadResult> {
	const url = `${clientConfig.baseUrl}${path}`;
	const headers: Record<string, string> = {
		...(options.headers as Record<string, string> | undefined)
	};

	if (clientConfig.getAuthToken) {
		const token = await clientConfig.getAuthToken();
		if (token) {
			headers['Authorization'] = `Bearer ${token}`;
		}
	}

	const response = await fetch(url, {
		...options,
		headers
	});

	if (!response.ok) {
		const contentType = response.headers.get('content-type') ?? '';
		if (contentType.includes('json')) {
			const errorBody = (await response.json()) as {
				title?: string;
				detail?: string;
				status?: number;
				instance?: string;
				errors?: Record<string, string[]>;
			};

			throw new ApiError(
				errorBody.status ?? response.status,
				errorBody.title ?? response.statusText,
				errorBody.detail,
				errorBody.instance,
				errorBody.errors
			);
		}

		const detail = (await response.text()) || undefined;
		throw new ApiError(response.status, response.statusText, detail, url);
	}

	return {
		blob: await response.blob(),
		fileName: parseContentDispositionFileName(response.headers.get('content-disposition')),
		contentType: response.headers.get('content-type')
	};
}

/**
 * Build query string from params object
 */
function buildQueryString(
	params: Record<string, unknown> | undefined
): string {
	if (!params) return '';

	const searchParams = new URLSearchParams();
	Object.entries(params).forEach(([key, value]) => {
		if (value !== undefined && value !== null) {
			searchParams.append(key, String(value));
		}
	});

	const query = searchParams.toString();
	return query ? `?${query}` : '';
}

export async function fetchTimelineReport(
	params: TimelineReportParams = {}
): Promise<TimelineReportResponse> {
	return apiFetch<TimelineReportResponse>(
		`/api/v1/reports/timeline${buildQueryString({
			categoryId: params.categoryId,
			groupBy: params.groupBy,
			fromDate: params.fromDate,
			toDate: params.toDate
		})}`
	);
}

/**
 * Type-safe API client functions
 */

// Devices
export const devices = {
	list: async (
		params?: paths['/api/v1/devices']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/devices']>>(`/api/v1/devices${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/devices/{id}']>>(`/api/v1/devices/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/devices']>) =>
		apiFetch<PostResponse<paths['/api/v1/devices']>>(`/api/v1/devices`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/devices/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/devices/{id}']>>(`/api/v1/devices/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	delete: async (id: string, reason: string) =>
		apiFetch<void>(`/api/v1/devices/${encodeURIComponent(id)}`, {
			method: 'DELETE',
			body: JSON.stringify({ reason })
		}),

	updateOwner: async (id: string, ownerId: string | null) =>
		apiFetch<void>(`/api/v1/devices/${encodeURIComponent(id)}/owner`, {
			method: 'PATCH',
			body: JSON.stringify({ ownerId })
		}),

	// F024 bulk operations — endpoints use POST (not PATCH/DELETE-with-body) to
	// sidestep client/proxy stripping of DELETE bodies.
	bulkUpdate: async (
		body: PostRequestBody<paths['/api/v1/devices/bulk/update']>
	) =>
		apiFetch<PostResponse<paths['/api/v1/devices/bulk/update']>>(
			`/api/v1/devices/bulk/update`,
			{
				method: 'POST',
				body: JSON.stringify(body)
			}
		),

	bulkDelete: async (
		body: PostRequestBody<paths['/api/v1/devices/bulk/delete']>
	) =>
		apiFetch<PostResponse<paths['/api/v1/devices/bulk/delete']>>(
			`/api/v1/devices/bulk/delete`,
			{
				method: 'POST',
				body: JSON.stringify(body)
			}
		),

	// F030 device tagging
	listTags: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/devices/{id}/tags']>>(
			`/api/v1/devices/${encodeURIComponent(id)}/tags`
		),

	addTag: async (id: string, tagId: string) =>
		apiFetch<PostResponse<paths['/api/v1/devices/{id}/tags']>>(
			`/api/v1/devices/${encodeURIComponent(id)}/tags`,
			{
				method: 'POST',
				body: JSON.stringify({ tagId })
			}
		),

	removeTag: async (id: string, tagId: string) =>
		apiFetch<void>(
			`/api/v1/devices/${encodeURIComponent(id)}/tags/${encodeURIComponent(tagId)}`,
			{ method: 'DELETE' }
		),

	syncTags: async (id: string, nextTagIds: string[]) => {
		const uniqueNextTagIds = Array.from(
			new Set(nextTagIds.filter((candidate): candidate is string => candidate.length > 0))
		);
		const currentTags = await devices.listTags(id);
		const currentTagIds = currentTags
			.map((tag) => tag.id)
			.filter((tagId): tagId is string => typeof tagId === 'string' && tagId.length > 0);

		const tagsToAdd = uniqueNextTagIds.filter((tagId) => !currentTagIds.includes(tagId));
		const tagsToRemove = currentTagIds.filter((tagId) => !uniqueNextTagIds.includes(tagId));

		await Promise.all([
			...tagsToAdd.map((tagId) => devices.addTag(id, tagId)),
			...tagsToRemove.map((tagId) => devices.removeTag(id, tagId))
		]);

		return devices.listTags(id);
	}
};

// Brands
export const brands = {
	list: async (
		params?: paths['/api/v1/brands']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/brands']>>(`/api/v1/brands${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/brands/{id}']>>(`/api/v1/brands/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/brands']>) =>
		apiFetch<PostResponse<paths['/api/v1/brands']>>(`/api/v1/brands`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/brands/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/brands/{id}']>>(`/api/v1/brands/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/brands/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		),

	merge: async (body: MergeEntityRequest) =>
		apiFetch<MergeEntityResponse>(`/api/v1/brands/merge`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	bulkDelete: async (body: PostRequestBody<paths['/api/v1/brands/bulk/delete']>) =>
		apiFetch<PostResponse<paths['/api/v1/brands/bulk/delete']>>(`/api/v1/brands/bulk/delete`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

// Categories
export const categories = {
	list: async (
		params?: paths['/api/v1/categories']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/categories']>>(`/api/v1/categories${buildQueryString(params)}`),

	// #132: the admin Categories page must render the whole hierarchy (and
	// let search reach every descendant), not just a page of root-level
	// categories. `/api/v1/categories/tree` already returns every category —
	// root through leaf, respecting `includeInactive` — nested under each
	// root's `children`; `list()` above stays paginated/root-oriented for
	// any other paginated-table consumer.
	tree: async (
		params?: paths['/api/v1/categories/tree']['get']['parameters']['query']
	) =>
		apiFetch<GetResponse<paths['/api/v1/categories/tree']>>(
			`/api/v1/categories/tree${buildQueryString(params)}`
		),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/categories/{id}']>>(`/api/v1/categories/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/categories']>) =>
		apiFetch<PostResponse<paths['/api/v1/categories']>>(`/api/v1/categories`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/categories/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/categories/{id}']>>(`/api/v1/categories/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/categories/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		),

	merge: async (body: MergeEntityRequest) =>
		apiFetch<MergeEntityResponse>(`/api/v1/categories/merge`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	bulkDelete: async (body: PostRequestBody<paths['/api/v1/categories/bulk/delete']>) =>
		apiFetch<PostResponse<paths['/api/v1/categories/bulk/delete']>>(`/api/v1/categories/bulk/delete`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

// Owners
export const owners = {
	list: async (
		params?: paths['/api/v1/owners']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/owners']>>(`/api/v1/owners${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/owners/{id}']>>(`/api/v1/owners/${encodeURIComponent(id)}`),

	// T11: Get current user (Bishop's task)
	me: async () =>
		apiFetch<GetResponse<paths['/api/v1/owners/{id}']>>(`/api/v1/owners/me`),

	create: async (body: PostRequestBody<paths['/api/v1/owners']>) =>
		apiFetch<PostResponse<paths['/api/v1/owners']>>(`/api/v1/owners`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/owners/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/owners/{id}']>>(`/api/v1/owners/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/owners/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		),

	// F020 v1 — self-service display-name update.
	updateMyProfile: async (
		body: components['schemas']['UpdateMyProfileRequest']
	) =>
		apiFetch<components['schemas']['OwnerResponse']>(`/api/v1/owners/me`, {
			method: 'PATCH',
			body: JSON.stringify(body)
		})
};

// Locations
export const locations = {
	list: async (
		params?: paths['/api/v1/locations']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/locations']>>(`/api/v1/locations${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/locations/{id}']>>(`/api/v1/locations/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/locations']>) =>
		apiFetch<PostResponse<paths['/api/v1/locations']>>(`/api/v1/locations`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/locations/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/locations/{id}']>>(`/api/v1/locations/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/locations/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		),

	merge: async (body: MergeEntityRequest) =>
		apiFetch<MergeEntityResponse>(`/api/v1/locations/merge`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	bulkDelete: async (body: PostRequestBody<paths['/api/v1/locations/bulk/delete']>) =>
		apiFetch<PostResponse<paths['/api/v1/locations/bulk/delete']>>(`/api/v1/locations/bulk/delete`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

// Networks
export const networks = {
	list: async (
		params?: paths['/api/v1/networks']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/networks']>>(`/api/v1/networks${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/networks/{id}']>>(`/api/v1/networks/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/networks']>) =>
		apiFetch<PostResponse<paths['/api/v1/networks']>>(`/api/v1/networks`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/networks/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/networks/{id}']>>(`/api/v1/networks/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/networks/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		),

	merge: async (body: MergeEntityRequest) =>
		apiFetch<MergeEntityResponse>(`/api/v1/networks/merge`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	bulkDelete: async (body: PostRequestBody<paths['/api/v1/networks/bulk/delete']>) =>
		apiFetch<PostResponse<paths['/api/v1/networks/bulk/delete']>>(`/api/v1/networks/bulk/delete`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

// Tags
export const tags = {
	list: async (
		params?: paths['/api/v1/tags']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/tags']>>(`/api/v1/tags${buildQueryString(params)}`),

	get: async (id: string) =>
		apiFetch<GetResponse<paths['/api/v1/tags/{id}']>>(`/api/v1/tags/${encodeURIComponent(id)}`),

	create: async (body: PostRequestBody<paths['/api/v1/tags']>) =>
		apiFetch<PostResponse<paths['/api/v1/tags']>>(`/api/v1/tags`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	update: async (id: string, body: PutRequestBody<paths['/api/v1/tags/{id}']>) =>
		apiFetch<PutResponse<paths['/api/v1/tags/{id}']>>(`/api/v1/tags/${encodeURIComponent(id)}`, {
			method: 'PUT',
			body: JSON.stringify(body)
		}),

	deactivate: async (id: string) =>
		apiFetch<void>(
			`/api/v1/tags/${encodeURIComponent(id)}/deactivate`,
			{
				method: 'PATCH'
			}
		)
};

// Imports
export const imports = {
	preview: async (formData: FormData) =>
		apiFetch<PostResponse<paths['/api/v1/imports/preview']>>(`/api/v1/imports/preview`, {
			method: 'POST',
			headers: {}, // Let browser set Content-Type with boundary
			body: formData
		}),

	commit: async (formData: FormData) =>
		apiFetch<PostResponse<paths['/api/v1/imports/commit']>>(`/api/v1/imports/commit`, {
			method: 'POST',
			headers: {}, // Let browser set Content-Type with boundary
			body: formData
		})
};

// Exports
export const exports = {
	devices: async (
		params?: paths['/api/v1/exports/devices']['get']['parameters']['query']
	) => {
		const url = `/api/v1/exports/devices${buildQueryString(params)}`;
		const response = await fetch(`${clientConfig.baseUrl}${url}`, {
			headers: {
				// T05: Inject auth header for export endpoint (blob download)
				...(clientConfig.getAuthToken
					? { Authorization: `Bearer ${await clientConfig.getAuthToken()}` }
					: {})
			}
		});

		if (!response.ok) {
			throw new ApiError(
				response.status,
				response.statusText,
				undefined,
				url
			);
		}

		return response.blob();
	}
};

// Audit Events
export const auditEvents = {
	list: async (
		params?: paths['/api/v1/audit-events']['get']['parameters']['query']
	) => apiFetch<GetResponse<paths['/api/v1/audit-events']>>(`/api/v1/audit-events${buildQueryString(params)}`)
};

// Reports
export const reports = {
	summary: async () => apiFetch<SummaryReportResponse>(`/api/v1/reports/summary`),

	eras: async (categoryId?: string | null) =>
		apiFetch<EraReportResponse>(
			`/api/v1/reports/eras${buildQueryString({ categoryId })}`
		),

	timeline: async (params: TimelineReportParams = {}) => fetchTimelineReport(params),

	warranties: async (days: number) =>
		apiFetch<WarrantyReportResponse>(
			`/api/v1/reports/warranties${buildQueryString({ ExpiringWithinDays: days, days })}`
		),

	insurance: async (
		params?: paths['/api/v1/reports/insurance']['get']['parameters']['query']
	) => apiFetchBlob(`/api/v1/reports/insurance${buildQueryString(params)}`)
};

// F025 — local-account fallback endpoints. Kept narrow on purpose; admin-side
// management lives in F025b.
export const localAuth = {
	login: async (body: { username: string; password: string }) =>
		apiFetch<PostResponse<paths['/api/v1/auth/local/login']>>(
			`/api/v1/auth/local/login`,
			{ method: 'POST', body: JSON.stringify(body) },
			{ anonymous: true }
		),

	changePassword: async (body: { currentPassword: string; newPassword: string }) =>
		apiFetch<void>(`/api/v1/auth/local/change-password`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

// #149 — personal API keys. `create` returns the plaintext credential exactly once;
// nothing else on this client can retrieve it again, so callers must surface it
// immediately or lose it.
export const apiKeys = {
	list: async (params?: paths['/api/v1/api-keys']['get']['parameters']['query']) =>
		apiFetch<GetResponse<paths['/api/v1/api-keys']>>(`/api/v1/api-keys${buildQueryString(params)}`),

	create: async (body: PostRequestBody<paths['/api/v1/api-keys']>) =>
		apiFetch<PostResponse<paths['/api/v1/api-keys']>>(`/api/v1/api-keys`, {
			method: 'POST',
			body: JSON.stringify(body)
		}),

	revoke: async (id: string) =>
		apiFetch<void>(`/api/v1/api-keys/${encodeURIComponent(id)}`, {
			method: 'DELETE'
		})
};

// Admin-only MCP endpoint control. The server remains disabled when no persisted
// setting exists; updating this value takes effect without restarting the API.
export const mcpSettings = {
		get: async () =>
			apiFetch<GetResponse<paths['/api/v1/settings/mcp']>>(`/api/v1/settings/mcp`),

		update: async (body: PutRequestBody<paths['/api/v1/settings/mcp']>) =>
			apiFetch<PutResponse<paths['/api/v1/settings/mcp']>>(`/api/v1/settings/mcp`, {
				method: 'PUT',
				body: JSON.stringify(body)
			})
};

// Spec 008: Admin-only bell feed of device creates/deletes made through an API key or MCP.
export const notifications = {
	list: async (params?: paths['/api/v1/notifications']['get']['parameters']['query']) =>
		apiFetch<GetResponse<paths['/api/v1/notifications']>>(
			`/api/v1/notifications${buildQueryString(params)}`
		),

	markSeen: async (body: PostRequestBody<paths['/api/v1/notifications/seen']>) =>
		apiFetch<void>(`/api/v1/notifications/seen`, {
			method: 'POST',
			body: JSON.stringify(body)
		})
};

const api = {
	devices,
	brands,
	categories,
	owners,
	locations,
	networks,
	tags,
	imports,
	exports,
	auditEvents,
	reports,
	localAuth,
	apiKeys,
	mcpSettings,
	notifications,
	setApiConfig
};

export default api;
