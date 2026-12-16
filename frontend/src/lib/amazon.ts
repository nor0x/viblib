import { AMAZON_TAG, AMAZON_TAG_DE } from '$app/env/public';

/**
 * Amazon stores with an Associates tag, and the time zones of the readers sent to each. A tag only
 * earns in its own store, so readers go to the store they'd actually buy from. The last configured
 * store takes everyone else.
 */
const stores = [
	{
		domain: 'www.amazon.de',
		tag: AMAZON_TAG_DE,
		// Germany, Austria, Switzerland, Liechtenstein and Luxembourg all shop on amazon.de.
		zones: ['Europe/Berlin', 'Europe/Busingen', 'Europe/Vienna', 'Europe/Zurich', 'Europe/Vaduz', 'Europe/Luxembourg']
	},
	{ domain: 'www.amazon.com', tag: AMAZON_TAG, zones: [] as string[] }
].filter((s) => s.tag !== '');

// The time zone tells roughly where the reader is without a location lookup, and unlike the browser
// language it doesn't send a German reader with an English browser to amazon.com.
const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
const store = stores.find((s) => s.zones.includes(zone)) ?? stores.at(-1);

/** Whether Amazon affiliate links (and the disclosure that has to go with them) are shown. */
export const amazonEnabled = store !== undefined;

/**
 * An Amazon book search for the title and author in the reader's store, carrying its Associates
 * tag. Books have no ISBN here, and a search also lands on the edition (paperback, Kindle, …) the
 * reader wants. Only call it when amazonEnabled is true.
 */
export function amazonUrl(title: string, author: string | null): string {
	const { domain, tag } = store!;
	const params = new URLSearchParams({ k: author ? `${title} ${author}` : title, i: 'stripbooks', tag });
	return `https://${domain}/s?${params}`;
}
