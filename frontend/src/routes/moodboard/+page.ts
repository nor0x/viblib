import { api } from '#lib/api.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch }) => {
	try {
		return { images: await api.moodboard(fetch) };
	} catch {
		return { images: [] };
	}
};
