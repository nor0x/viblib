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
			<a href="/" class:active={!isBooks}>Vibes</a>
			<a href="/books" class:active={isBooks}>Books</a>
		</nav>
		<button class="btn" onclick={surprise} disabled={shuffling}>
			<span aria-hidden="true">✦</span> Surprise me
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
	@media (max-width: 560px) {
		.bar {
			gap: 10px;
		}
		.brand span:last-child {
			display: none;
		}
	}
</style>
