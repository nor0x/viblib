import type { BoardImage } from '#lib/moodboard.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch }) => {
	const res = await fetch('/api/moodboard');
	return { images: res.ok ? ((await res.json()) as BoardImage[]) : [] };
};
