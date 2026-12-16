import { defineEnvVars } from '@sveltejs/kit/env';

export const variables = defineEnvVars({
	SITE_URL: {
		public: true,
		// Baked into index.html at build time, where link previews read it.
		static: true,
		description:
			'Public origin of the site, e.g. https://example.com. Makes the og:/twitter: URLs in app.html absolute; unset, they stay root-relative.',
		schema: (value) => (value ?? '').trim().replace(/\/+$/, '')
	},
	AMAZON_TAG: {
		public: true,
		static: true,
		description:
			'Amazon.com Associates tracking ID, e.g. viblib-20. Adds "Amazon" links to books and the affiliate disclosure to the stats page; with no Amazon tag set, neither is shown.',
		schema: (value) => (value ?? '').trim()
	},
	AMAZON_TAG_DE: {
		public: true,
		static: true,
		description:
			'Amazon.de Associates tracking ID, e.g. viblib-21. Readers in Germany, Austria, Switzerland, Liechtenstein and Luxembourg get amazon.de links with it.',
		schema: (value) => (value ?? '').trim()
	}
});
