import { api, type Count } from '#lib/api.js';
import { pagedList } from '#lib/paged.svelte.js';
import { settings } from '#lib/settings.svelte.js';
import type { PageLoad } from './$types';

// The A–Z counts only change with the search, so clicking through letters doesn't refetch them.
let letters: { key: string; promise: Promise<Count[]> } | undefined;

export const load: PageLoad = async ({ fetch, url }) => {
	const q = url.searchParams.get('q');
	const sort = url.searchParams.get('sort') ?? 'popular';
	const letter = sort === 'title' ? url.searchParams.get('letter')?.toUpperCase() || null : null;
	if (sort === 'title' && letters?.key !== `${q}|${settings.nsfw}`) {
		const promise = api.bookLetters(fetch, { q });
		letters = { key: `${q}|${settings.nsfw}`, promise };
		promise.catch(() => (letters = undefined));
	}
	const [books, letterCounts] = await Promise.all([
		pagedList(`books?${q}|${sort}|${letter}|${settings.nsfw}`, fetch, (f, page) => api.books(f, { q, sort, letter, page })),
		sort === 'title' ? letters!.promise : null
	]);
	return { books, letters: letterCounts, q, sort, letter };
};
