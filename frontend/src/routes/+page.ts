import { api } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	const q = url.searchParams.get('q');
	const flair = url.searchParams.get('flair');
	const sort = url.searchParams.get('sort') ?? 'top';
	const page = Number(url.searchParams.get('page') ?? 1);
	const [posts, flairs, stats] = await Promise.all([
		api.posts(fetch, { q, flair, sort, page }),
		api.flairs(fetch),
		api.stats(fetch)
	]);
	return { posts, flairs, stats, q, flair, sort };
};
