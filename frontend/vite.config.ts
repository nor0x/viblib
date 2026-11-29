import adapter from '@sveltejs/adapter-static';
import { sveltekit } from '@sveltejs/kit/vite';
import { defineConfig } from 'vite';

const api = process.env.VIBESHELF_API ?? 'http://localhost:5087';

export default defineConfig({
	plugins: [
		sveltekit({
			compilerOptions: {
				// Force runes mode for the project, except for libraries. Can be removed in svelte 6.
				runes: ({ filename }) =>
					filename.split(/[/\\]/).includes('node_modules') ? undefined : true
			},
			// Single-page app: the .NET API serves the build from wwwroot with an index.html fallback.
			adapter: adapter({ fallback: 'index.html' })
		})
	],
	server: {
		// Allow access through forwarding proxies (e.g. remote dev environments).
		allowedHosts: true,
		proxy: {
			'/api': api,
			'/images': api,
			'/covers': api,
			'/thumbs': api
		}
	}
});
