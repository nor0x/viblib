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
	const isBoard = $derived(page.url.pathname.startsWith('/moodboard'));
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
			<span class="name">Vibe Shelf</span>
		</a>
		<nav>
			<a href="/" class:active={!isBooks && !isSearch && !isBoard}>
				Vibes
			</a>
			<a href="/books" class:active={isBooks}>Books</a>
			<a
				href="/moodboard"
				class="board-link"
				class:active={isBoard}
				aria-label="Moodboard"
			>
				<svg
					viewBox="0 0 24 24"
					width="17"
					height="17"
					aria-hidden="true"
				>
					<rect
						x="3"
						y="3"
						width="8"
						height="10"
						rx="2"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
					/>
					<rect
						x="13"
						y="3"
						width="8"
						height="6"
						rx="2"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
					/>
					<rect
						x="3"
						y="15"
						width="8"
						height="6"
						rx="2"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
					/>
					<rect
						x="13"
						y="11"
						width="8"
						height="10"
						rx="2"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
					/>
				</svg>
				<span class="label">Moodboard</span>
			</a>
		</nav>
		<div class="actions">
			<a class="action" class:active={isSearch} href="/search" aria-label="Search">
				<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
					<circle cx="10.5" cy="10.5" r="6.5" fill="none" stroke="currentColor" stroke-width="2" />
					<path d="m15.5 15.5 5 5" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
				</svg>
				<span class="label">Search</span>
			</a>
			<button class="action" onclick={surprise} disabled={shuffling} aria-label="Surprise me: open a random vibe">
				<span class="glyph" aria-hidden="true">✦</span><span class="label">Surprise me</span>
			</button>
		</div>
	</div>
</header>

<main class:board={isBoard}>
	{@render children()}
</main>

<!-- The moodboard fills the screen below the header; no footer to scroll to. -->
{#if !isBoard}
<footer class="container muted">
	Images and recommendations collected from
	<a href="https://www.reddit.com/r/BooksThatFeelLikeThis/" target="_blank" rel="noreferrer">r/BooksThatFeelLikeThis</a>
	via the Arctic Shift archive · book data and covers from
	<a href="https://openlibrary.org" target="_blank" rel="noreferrer">Open Library</a>
	<br />
	<a href="/stats">Stats &amp; about</a> · made by <a href="https://johnnys.page" target="_blank" rel="noreferrer">Johnny</a>
</footer>
{/if}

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
		gap: 20px;
		height: 60px;
	}
	.brand {
		display: flex;
		align-items: center;
		gap: 8px;
		flex: none;
		font-family: var(--serif);
		font-size: 22px;
		font-weight: 600;
		text-decoration: none;
		white-space: nowrap;
	}
	.mark {
		color: var(--accent);
	}
	nav {
		display: flex;
		gap: 4px;
		flex: 1;
		min-width: 0;
	}
	/* Every control in the bar is 40px tall, text links and icon buttons alike. */
	nav a,
	.action {
		display: inline-flex;
		align-items: center;
		justify-content: center;
		gap: 7px;
		height: 40px;
		padding: 0 14px;
		border-radius: 999px;
		white-space: nowrap;
		text-decoration: none;
		font-weight: 500;
		line-height: 1;
	}
	nav a {
		color: var(--ink-2);
	}
	nav a.active {
		color: var(--ink);
		background: var(--paper-2);
	}
	.actions {
		display: flex;
		gap: 8px;
		flex: none;
	}
	.action {
		border: 1px solid var(--line);
		background: var(--card);
		color: var(--ink);
		font: inherit;
		font-weight: 500;
		cursor: pointer;
		transition: border-color 0.15s;
	}
	.action:hover,
	.action.active {
		border-color: var(--accent);
	}
	.action:disabled {
		cursor: progress;
	}
	.glyph {
		font-size: 15px;
		/* The ✦ glyph sits taller than the text; keep it from stretching the button. */
		line-height: 1;
	}
	main {
		min-height: calc(100vh - 140px);
	}
	main.board {
		min-height: 0;
	}
	footer {
		padding: 40px 20px;
		font-size: 13px;
		text-align: center;
		line-height: 1.9;
	}
	/*
	 * Labels drop out in stages as the bar gets narrower (widths measured, not guessed):
	 * everything fits from 900px; below that Search and Surprise become icons; below 640px the
	 * logo text and the Moodboard label go too; below 360px the logo mark makes room as well.
	 */
	@media (max-width: 899px) {
		.action .label {
			display: none;
		}
		.action {
			width: 40px;
			padding: 0;
		}
	}
	@media (max-width: 639px) {
		.bar {
			gap: 10px;
		}
		.brand .name,
		.board-link .label {
			display: none;
		}
		nav a {
			padding: 0 12px;
		}
		.board-link {
			width: 40px;
			padding: 0;
		}
	}
	@media (max-width: 359px) {
		/* "Vibes" goes home too. */
		.brand {
			display: none;
		}
		nav a {
			padding: 0 10px;
		}
	}
</style>
