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
			'Amazon Associates tracking ID, e.g. viblib-20. Adds "Amazon" links to books and the affiliate disclosure to the footer; unset, neither is shown.',
		schema: (value) => (value ?? '').trim()
	},
	AMAZON_DOMAIN: {
		public: true,
		static: true,
		description:
			'Amazon store the tracking ID belongs to, e.g. www.amazon.de. Defaults to www.amazon.com.',
		schema: (value) => (value ?? '').trim().replace(/^https?:\/\//, '').replace(/\/+$/, '') || 'www.amazon.com'
	}
});
