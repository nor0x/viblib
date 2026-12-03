import { api, type StatsDetail } from '#lib/api.js';
import type { BoardImage } from '#lib/moodboard.js';
import { pagedList } from '#lib/paged.svelte.js';
import { settings } from '#lib/settings.svelte.js';
import type { PageLoad } from './$types';

let detail: { nsfw: boolean; promise: Promise<StatsDetail | null> } | undefined;
let wall: { nsfw: boolean; promise: Promise<BoardImage[]> } | undefined;

export const load: PageLoad = async ({ fetch, url }) => {
	const q = url.searchParams.get('q');
	const flair = url.searchParams.get('flair');
	const sort = url.searchParams.get('sort') ?? 'new';
	const [posts, flairs, stats] = await Promise.all([
		pagedList(`posts?${q}|${flair}|${sort}|${settings.nsfw}`, fetch, (f, page) => api.posts(f, { q, flair, sort, page })),
		api.flairs(fetch),
		api.stats(fetch)
	]);
	// Not awaited: the stats ticker fills in when it arrives instead of holding up the page. Kept
	// across sort and page changes, so the ticker doesn't restart on every click.
	if (!detail || detail.nsfw !== settings.nsfw) {
		detail = { nsfw: settings.nsfw, promise: api.statsDetail(fetch).catch(() => null) };
	}
	// The hero's wall of images, the same way: a fresh sample per visit, not per click.
	if (!wall || wall.nsfw !== settings.nsfw) {
		wall = { nsfw: settings.nsfw, promise: api.moodboard(fetch, 60).catch(() => []) };
	}
	return { posts, flairs, stats, detail: detail.promise, wall: wall.promise, q, flair, sort };
};
