import { defineEnvVars } from '@sveltejs/kit/env';

export const variables = defineEnvVars({
	SITE_URL: {
		public: true,
		// Baked into index.html at build time, where link previews read it.
		static: true,
		description:
			'Public origin of the site, e.g. https://example.com. Makes the og:/twitter: URLs in app.html absolute; unset, they stay root-relative.',
		schema: (value) => (value ?? '').trim().replace(/\/+$/, '')
	}
});
