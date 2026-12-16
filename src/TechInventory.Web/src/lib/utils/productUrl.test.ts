import { describe, expect, it } from 'vitest';
import { isValidProductUrl, safeProductHref } from './productUrl';

describe('isValidProductUrl', () => {
	it.each([
		'https://example.com/shaver',
		'http://example.com/shaver?ref=a%20b',
		'  https://example.com/shaver  '
	])('accepts %j', (url) => {
		expect(isValidProductUrl(url)).toBe(true);
	});

	it.each([
		'https://example.com/shaver https://example.com/shaver',
		'https://example.com/shaver\nhttps://example.com/shaver',
		'javascript:alert(1)',
		'data:text/html,<script>alert(1)</script>',
		'ftp://example.com/manual.pdf',
		'example.com/shaver',
		''
	])('rejects %j', (url) => {
		expect(isValidProductUrl(url)).toBe(false);
	});
});

describe('safeProductHref', () => {
	it('links a valid URL', () => {
		expect(safeProductHref(' https://example.com/shaver ')).toBe('https://example.com/shaver');
	});

	it.each([null, undefined, 'javascript:alert(1)', 'https://a.com/x https://a.com/x'])(
		'does not link %j',
		(value) => {
			expect(safeProductHref(value)).toBeUndefined();
		}
	);
});
