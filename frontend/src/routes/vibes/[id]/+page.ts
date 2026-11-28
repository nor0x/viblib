import { error } from '@sveltejs/kit';
import { api, ApiError } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, params }) => {
	try {
		return { post: await api.post(fetch, params.id) };
	} catch (e) {
		if (e instanceof ApiError && e.status === 404) error(404, 'This vibe is not on the shelf.');
		throw e;
	}
};
