import { AMAZON_DOMAIN, AMAZON_TAG } from '$app/env/public';

/** Whether Amazon affiliate links (and the disclosure that has to go with them) are shown. */
export const amazonEnabled = AMAZON_TAG !== '';

/**
 * An Amazon book search for the title and author, carrying the Associates tag. Books have no ISBN
 * here, and a search also lands on the edition (paperback, Kindle, …) the reader wants.
 */
export function amazonUrl(title: string, author: string | null): string {
	const params = new URLSearchParams({ k: author ? `${title} ${author}` : title, i: 'stripbooks', tag: AMAZON_TAG });
	return `https://${AMAZON_DOMAIN}/s?${params}`;
}
