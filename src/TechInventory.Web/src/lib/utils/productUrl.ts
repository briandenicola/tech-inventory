/**
 * Mirrors the API's product-URL write rule (`DeviceValidationRules.IsValidProductUrl`):
 * one absolute http(s) URL with no whitespace inside it.
 *
 * `new URL()` alone would accept "https://a/x https://a/x" (it percent-encodes
 * the space) and "javascript:…".
 */
export function isValidProductUrl(value: string): boolean {
	const trimmed = value.trim();
	if (trimmed === '' || /\s/.test(trimmed)) {
		return false;
	}
	try {
		const { protocol } = new URL(trimmed);
		return protocol === 'http:' || protocol === 'https:';
	} catch {
		return false;
	}
}

/**
 * The href to render for a stored product URL, or undefined to show it as plain
 * text. Rows written before the API enforced the rule can still hold a doubled
 * or non-http(s) value, and a `javascript:` href would run on click.
 */
export function safeProductHref(value: string | null | undefined): string | undefined {
	return value && isValidProductUrl(value) ? value.trim() : undefined;
}
