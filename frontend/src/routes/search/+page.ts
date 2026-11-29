import { api } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	const q = url.searchParams.get('q')?.trim() ?? '';
	const vibes = Number(url.searchParams.get('vibes') ?? 24);
	const [result, moods] = await Promise.all([q ? api.search(fetch, q, vibes) : Promise.resolve(null), api.moods(fetch)]);
	return { q, vibes, result, moods };
};
