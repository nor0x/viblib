import { error } from '@sveltejs/kit';
import { api, ApiError } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, params }) => {
	const id = Number(params.id);
	if (!Number.isInteger(id)) error(404, 'Book not found');
	try {
		return { book: await api.book(fetch, id) };
	} catch (e) {
		if (e instanceof ApiError && e.status === 404) error(404, 'Book not found');
		throw e;
	}
};
