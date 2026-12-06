<script lang="ts">
	import '../app.css';
	import logoLight from '#lib/assets/logo_light.png';
	import logoLightHover from '#lib/assets/logo_light_hover.png';
	import logoDark from '#lib/assets/logo_dark.png';
	import logoDarkHover from '#lib/assets/logo_dark_hover.png';
	import iconLight from '#lib/assets/icon_light.png';
	import iconDark from '#lib/assets/icon_dark.png';
	import { page } from '$app/state';
	import { goto } from '$app/navigation';
	import { api } from '#lib/api.js';
	import { settings } from '#lib/settings.svelte.js';
	import MoodboardIcon from '#lib/components/MoodboardIcon.svelte';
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
	const isAbout = $derived(page.url.pathname.startsWith('/stats'));
	const dark = $derived(settings.theme === 'dark');

	// Touch has no hover: light the logo up while a finger is on it, and a beat after, so the
	// colored shelf shows before the page changes.
	let lit = $state(false);
	let litTimer: ReturnType<typeof setTimeout> | undefined;
	function press(e: PointerEvent) {
		if (e.pointerType === 'mouse') return;
		clearTimeout(litTimer);
		lit = true;
	}
	function release(e: PointerEvent) {
		if (e.pointerType === 'mouse') return;
		clearTimeout(litTimer);
		litTimer = setTimeout(() => (lit = false), 700);
	}
</script>

<svelte:head>
	<link rel="preconnect" href="https://fonts.googleapis.com" />
	<link
		rel="stylesheet"
		href="https://fonts.googleapis.com/css2?family=Fraunces:opsz,wght@9..144,500;9..144,600&family=Inter:wght@400;500;600&display=swap"
	/>
	<title>VibLib · books that feel like this</title>
</svelte:head>

<header>
	<div class="container bar">
		<a
			href="/"
			class="brand"
			class:lit
			aria-label="VibLib home"
			onpointerdown={press}
			onpointerup={release}
			onpointercancel={release}
		>
			<!-- Both themes' plain and colored shelves, stacked; CSS shows the theme's pair and fades between them. -->
			<span class="logo" aria-hidden="true">
				<img class="light base" src={logoLight} alt="" width="343" height="120" />
				<img class="light over" src={logoLightHover} alt="" width="343" height="120" />
				<img class="dark base" src={logoDark} alt="" width="343" height="120" />
				<img class="dark over" src={logoDarkHover} alt="" width="343" height="120" />
			</span>
			<!-- Narrow screens: just the plant. -->
			<span class="logo-mini" aria-hidden="true">
				<img class="light" src={iconLight} alt="" width="96" height="120" />
				<img class="dark" src={iconDark} alt="" width="96" height="120" />
			</span>
		</a>
		<nav>
			<a
				href="/"
				class:active={!isBooks && !isSearch && !isBoard && !isAbout}
				aria-label="Vibes"
			>
				<!-- Sparkles: the mood a post sets. -->
				<svg viewBox="0 0 24 24" width="17" height="17" aria-hidden="true">
					<path
						d="M10 3.5 11.6 8.4 16.5 10 11.6 11.6 10 16.5 8.4 11.6 3.5 10 8.4 8.4Z"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
						stroke-linejoin="round"
					/>
					<path
						d="M18 14.5v6M15 17.5h6"
						stroke="currentColor"
						stroke-width="2"
						stroke-linecap="round"
					/>
				</svg>
				<span class="label">Vibes</span>
			</a>
			<a href="/books" class:active={isBooks} aria-label="Books">
				<!-- An open book. -->
				<svg viewBox="0 0 24 24" width="17" height="17" aria-hidden="true">
					<path
						d="M12 6.5C10.5 5 8 4.5 3 4.5v14c5 0 7.5.5 9 2 1.5-1.5 4-2 9-2v-14c-5 0-7.5.5-9 2Zm0 0v14"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
						stroke-linejoin="round"
					/>
				</svg>
				<span class="label">Books</span>
			</a>
			<a
				href="/moodboard"
				class="board-link"
				class:active={isBoard}
				aria-label="Moodboard"
			>
				<MoodboardIcon />
				<span class="label">Moodboard</span>
			</a>
		</nav>
		<div class="actions">
			<a
				class="action"
				class:active={isSearch}
				href="/search"
				aria-label="Search"
			>
				<svg
					viewBox="0 0 24 24"
					width="18"
					height="18"
					aria-hidden="true"
				>
					<circle
						cx="10.5"
						cy="10.5"
						r="6.5"
						fill="none"
						stroke="currentColor"
						stroke-width="2"
					/>
					<path
						d="m15.5 15.5 5 5"
						stroke="currentColor"
						stroke-width="2"
						stroke-linecap="round"
					/>
				</svg>
				<span class="label">Search</span>
			</a>
			<button
				class="action"
				onclick={surprise}
				disabled={shuffling}
				aria-label="Surprise me: open a random vibe"
			>
				<span class="glyph" aria-hidden="true">
					<svg
						xmlns="http://www.w3.org/2000/svg"
						viewBox="0 0 24 24"
						width="18"
						height="18"
						fill="currentColor"
					>
						<path
							d="M10.9979 1.58018C11.6178 1.22132 12.3822 1.22132 13.0021 1.58018L20.5021 5.92229C21.1197 6.27987 21.5 6.93946 21.5 7.65314V16.3469C21.5 17.0606 21.1197 17.7202 20.5021 18.0778L13.0021 22.4199C12.3822 22.7788 11.6178 22.7788 10.9979 22.4199L3.49793 18.0778C2.88029 17.7202 2.5 17.0606 2.5 16.3469V7.65314C2.5 6.93947 2.88029 6.27987 3.49793 5.92229L10.9979 1.58018ZM4.5 7.65314V7.65792L11.0021 11.4223C11.6197 11.7799 12 12.4395 12 13.1531V20.689L19.5 16.3469V7.65314L12 3.31104L4.5 7.65314ZM6.13208 12.3C6.13206 11.7477 5.74432 11.0761 5.26604 10.7999C4.78776 10.5238 4.40004 10.7476 4.40006 11.2999C4.40008 11.8522 4.78782 12.5238 5.2661 12.7999C5.74439 13.0761 6.1321 12.8523 6.13208 12.3ZM8.72899 18.7982C9.20728 19.0743 9.59499 18.8505 9.59497 18.2982C9.59495 17.7459 9.20721 17.0743 8.72893 16.7982C8.25065 16.522 7.86293 16.7459 7.86295 17.2982C7.86297 17.8504 8.25071 18.522 8.72899 18.7982ZM5.2661 16.799C5.74439 17.0751 6.1321 16.8513 6.13208 16.299C6.13206 15.7467 5.74432 15.0751 5.26604 14.799C4.78776 14.5228 4.40004 14.7467 4.40006 15.2989C4.40008 15.8512 4.78782 16.5228 5.2661 16.799ZM8.72851 14.7995C9.20679 15.0756 9.5945 14.8518 9.59448 14.2995C9.59446 13.7472 9.20673 13.0756 8.72844 12.7995C8.25016 12.5233 7.86245 12.7471 7.86246 13.2994C7.86248 13.8517 8.25022 14.5233 8.72851 14.7995ZM14.8979 8.00001C15.3762 7.72388 15.3762 7.27619 14.8979 7.00006C14.4196 6.72394 13.6441 6.72394 13.1658 7.00006C12.6875 7.27619 12.6875 7.72388 13.1658 8.00001C13.6441 8.27614 14.4196 8.27614 14.8979 8.00001ZM10.0981 7.00006C10.5764 7.27619 10.5764 7.72388 10.0981 8.00001C9.61982 8.27614 8.84434 8.27614 8.36604 8.00001C7.88774 7.72388 7.88774 7.27619 8.36604 7.00006C8.84434 6.72394 9.61982 6.72394 10.0981 7.00006ZM15.9954 15.3495C16.5932 15.0043 17.0779 14.1649 17.0779 13.4745C17.0779 12.7842 16.5933 12.5044 15.9955 12.8496C15.3977 13.1948 14.9131 14.0342 14.913 14.7246C14.913 15.4149 15.3976 15.6947 15.9954 15.3495Z"
						></path>
					</svg>
				</span><span class="label">Surprise me</span>
			</button>
			<button
				class="action theme"
				onclick={() => settings.setTheme(dark ? 'light' : 'dark')}
				aria-label={dark ? 'Switch to light mode' : 'Switch to dark mode'}
				title={dark ? 'Light mode' : 'Dark mode'}
			>
				<!-- Shows where a click takes you: the sun in the dark, the moon in the light. -->
				{#if dark}
					<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
						<circle cx="12" cy="12" r="4.5" fill="none" stroke="currentColor" stroke-width="2" />
						<path
							d="M12 2v2M12 20v2M2 12h2M20 12h2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"
							stroke="currentColor"
							stroke-width="2"
							stroke-linecap="round"
						/>
					</svg>
				{:else}
					<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
						<path
							d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5Z"
							fill="none"
							stroke="currentColor"
							stroke-width="2"
							stroke-linejoin="round"
						/>
					</svg>
				{/if}
			</button>
			<a
				class="action about"
				class:active={isAbout}
				href="/stats"
				aria-label="Stats and about"
				title="Stats & about"
			>
				<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
					<circle cx="12" cy="12" r="9" fill="none" stroke="currentColor" stroke-width="2" />
					<path d="M12 11v5.5" stroke="currentColor" stroke-width="2" stroke-linecap="round" />
					<circle cx="12" cy="7.5" r="1.25" fill="currentColor" />
				</svg>
			</a>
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
	via the <a href="https://github.com/ArthurHeitmann/arctic_shift" target="_blank" rel="noreferrer">Arctic Shift</a> archive · book data and covers from
	<a href="https://openlibrary.org" target="_blank" rel="noreferrer">Open Library</a>
	<br />
	<a href="/stats">Stats &amp; about</a> · made by <a href="https://johnnys.page" target="_blank" rel="noreferrer">Johnny</a>
	<span class="footer-icon" aria-hidden="true">
		<img class="light" src={iconLight} alt="" width="96" height="120" />
		<img class="dark" src={iconDark} alt="" width="96" height="120" />
	</span>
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
	/* Each theme shows only its own artwork; app.html sets data-theme before first paint. */
	:global(:root[data-theme='dark']) .light,
	:global(:root:not([data-theme='dark'])) .dark {
		display: none;
	}
	.brand {
		display: flex;
		align-items: center;
		flex: none;
		border-radius: 8px;
	}
	.logo,
	.logo-mini {
		display: grid;
		transition: transform 0.3s ease;
	}
	.logo img,
	.logo-mini img {
		grid-area: 1 / 1;
		width: auto;
	}
	.logo img {
		height: 40px;
		transition: opacity 0.3s ease;
	}
	.logo .over {
		opacity: 0;
	}
	.logo-mini {
		display: none;
		transform-origin: 50% 100%;
	}
	.logo-mini img {
		height: 30px;
	}
	/* Hover (real pointers only, so touch doesn't stick), keyboard focus, or a tap: color the shelf. */
	@media (hover: hover) {
		.brand:hover .logo .base {
			opacity: 0;
		}
		.brand:hover .logo .over {
			opacity: 1;
		}
		.brand:hover .logo {
			transform: translateY(-1px);
		}
		.brand:hover .logo-mini {
			transform: rotate(-6deg);
		}
	}
	.brand:focus-visible .logo .base,
	.brand.lit .logo .base {
		opacity: 0;
	}
	.brand:focus-visible .logo .over,
	.brand.lit .logo .over {
		opacity: 1;
	}
	.brand:focus-visible .logo,
	.brand.lit .logo {
		transform: translateY(-1px);
	}
	.brand:focus-visible .logo-mini,
	.brand.lit .logo-mini {
		transform: rotate(-6deg);
	}
	@media (prefers-reduced-motion: reduce) {
		.logo,
		.logo-mini,
		.logo img {
			transition: none;
		}
		.brand .logo,
		.brand .logo-mini {
			transform: none !important;
		}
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
	/* Icon only at every width. */
	.theme,
	.about {
		width: 40px;
		padding: 0;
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
	.footer-icon {
		display: flex;
		justify-content: center;
		margin-top: 24px;
	}
	.footer-icon img {
		height: 36px;
		width: auto;
	}
	/*
	 * Labels drop out in stages as the bar gets narrower (widths measured, not guessed):
	 * everything fits from 920px; below that Search and Surprise become icons; below 760px the
	 * bookshelf logo shrinks to the plant and the Moodboard label goes; below 520px Vibes and Books
	 * become icons as well; below 420px the plant makes room and the buttons close up.
	 */
	@media (max-width: 919px) {
		.action .label {
			display: none;
		}
		.action {
			width: 40px;
			padding: 0;
		}
	}
	@media (max-width: 759px) {
		.bar {
			gap: 10px;
		}
		.logo,
		.board-link .label {
			display: none;
		}
		.logo-mini {
			display: grid;
		}
		nav a {
			padding: 0 12px;
		}
		.board-link {
			width: 40px;
			padding: 0;
		}
	}
	@media (max-width: 519px) {
		nav .label {
			display: none;
		}
		nav a {
			width: 40px;
			padding: 0;
		}
	}
	@media (max-width: 419px) {
		/* "Vibes" goes home too. */
		.brand {
			display: none;
		}
		nav {
			gap: 2px;
		}
		.actions {
			gap: 4px;
		}
	}
</style>
