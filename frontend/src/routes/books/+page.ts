import { api } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	const q = url.searchParams.get('q');
	const sort = url.searchParams.get('sort') ?? 'popular';
	const page = Number(url.searchParams.get('page') ?? 1);
	return { books: await api.books(fetch, { q, sort, page }), q, sort };
};
