import { api, type PostDetail } from '#lib/api.js';
import { imageFile, type BoardImage } from '#lib/moodboard.js';
import type { PageLoad } from './$types';

export const load: PageLoad = async ({ fetch, url }) => {
	// ?post=…&image=… opens the board on that image (the home page's wall links here).
	const post = url.searchParams.get('post');
	const file = url.searchParams.get('image');
	const [images, detail] = await Promise.all([
		api.moodboard(fetch).catch(() => [] as BoardImage[]),
		post && file ? api.post(fetch, post).catch(() => null) : null
	]);
	const image = detail?.images.find((i) => imageFile(i.url) === file);
	const focus: { image: BoardImage; detail: PostDetail } | null =
		detail && image
			? {
					image: {
						postId: detail.id,
						title: detail.title,
						// Its thumbnail if the sample has it; the full image does for one tile otherwise.
						thumb: images.find((i) => i.full === image.url)?.thumb ?? image.url,
						full: image.url,
						width: image.width ?? 800,
						height: image.height ?? 1000
					},
					detail
				}
			: null;
	return { images, focus };
};
