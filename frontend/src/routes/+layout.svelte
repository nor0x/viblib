<script lang="ts">
	import '../app.css';
	import favicon from '#lib/assets/favicon.svg';
	import { page } from '$app/state';
	import { goto } from '$app/navigation';
	import { api } from '#lib/api.js';
	import type { LayoutProps } from './$types';

	let { children }: LayoutProps = $props();
	let shuffling = $state(false);

	async function surprise() {
		shuffling = true;
		try {
			const { id } = await api.randomPost(fetch);
			await goto(`/vibes/${id}`);
		} finally {
			shuffling = false;
		}
	}

	const isBooks = $derived(page.url.pathname.startsWith('/books'));
	const isSearch = $derived(page.url.pathname.startsWith('/search'));
</script>

<svelte:head>
	<link rel="icon" href={favicon} />
	<link rel="preconnect" href="https://fonts.googleapis.com" />
	<link
		rel="stylesheet"
		href="https://fonts.googleapis.com/css2?family=Fraunces:opsz,wght@9..144,500;9..144,600&family=Inter:wght@400;500;600&display=swap"
	/>
	<title>Vibe Shelf · books that feel like this</title>
</svelte:head>

<header>
	<div class="container bar">
		<a href="/" class="brand">
			<span class="mark" aria-hidden="true">❦</span>
			<span>Vibe Shelf</span>
		</a>
		<nav>
			<a href="/" class:active={!isBooks && !isSearch}>Vibes</a>
			<a href="/books" class:active={isBooks}>Books</a>
		</nav>
		<a class="btn search" class:active={isSearch} href="/search" aria-label="Search">
			<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
				<circle cx="10.5" cy="10.5" r="6.5" fill="none" stroke="currentColor" stroke-width="2" />
				<path d="m15.5 15.5 5 5" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
			</svg>
			<span class="label">Search</span>
		</a>
		<button class="btn surprise" onclick={surprise} disabled={shuffling} aria-label="Surprise me: open a random vibe">
			<span aria-hidden="true">✦</span> <span class="label">Surprise me</span>
		</button>
	</div>
</header>

<main>
	{@render children()}
</main>

<footer class="container muted">
	Images and recommendations collected from
	<a href="https://www.reddit.com/r/BooksThatFeelLikeThis/" target="_blank" rel="noreferrer">r/BooksThatFeelLikeThis</a>
	via the Arctic Shift archive · book data and covers from
	<a href="https://openlibrary.org" target="_blank" rel="noreferrer">Open Library</a>
</footer>

<style>
	header {
		position: sticky;
		top: 0;
		z-index: 10;
		background: color-mix(in srgb, var(--paper) 88%, transparent);
		backdrop-filter: blur(10px);
		border-bottom: 1px solid var(--line);
	}
	.bar {
		display: flex;
		align-items: center;
		gap: 24px;
		height: 60px;
	}
	.brand {
		display: flex;
		align-items: center;
		gap: 8px;
		font-family: var(--serif);
		font-size: 22px;
		font-weight: 600;
		text-decoration: none;
	}
	.mark {
		color: var(--accent);
	}
	nav {
		display: flex;
		gap: 4px;
		flex: 1;
	}
	nav a {
		padding: 6px 12px;
		border-radius: 999px;
		text-decoration: none;
		color: var(--ink-2);
		font-weight: 500;
	}
	nav a.active {
		color: var(--ink);
		background: var(--paper-2);
	}
	main {
		min-height: calc(100vh - 140px);
	}
	footer {
		padding: 40px 20px;
		font-size: 13px;
		text-align: center;
	}
	.surprise,
	.search {
		white-space: nowrap;
	}
	.search.active {
		border-color: var(--accent);
	}
	@media (max-width: 560px) {
		.bar {
			gap: 10px;
		}
		.brand span:last-child {
			display: none;
		}
	}
	/* Narrow phones: the shuffle button becomes an icon so the header stays on one line. */
	@media (max-width: 400px) {
		.surprise .label,
		.search .label {
			display: none;
		}
		.surprise,
		.search {
			padding: 8px 12px;
		}
		nav a {
			padding: 6px 10px;
		}
	}
</style>
