<script lang="ts">
	import { goto } from '$app/navigation';
	import { page } from '$app/state';
	import type { BookSummary } from '#lib/api.js';
	import BookCover from '#lib/components/BookCover.svelte';
	import InfiniteScroll from '#lib/components/InfiniteScroll.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	let search = $derived(data.q ?? '');
	const books = $derived(data.books);
	let indexTop = $state<HTMLElement>();
	let track = $state<HTMLElement>();
	// Which ends of the letter row have letters scrolled out of sight, to fade those edges.
	let hidden = $state({ start: false, end: false });

	function measure() {
		if (!track) return;
		const { scrollLeft, clientWidth, scrollWidth } = track;
		hidden = { start: scrollLeft > 1, end: scrollLeft + clientWidth < scrollWidth - 1 };
	}

	$effect(() => {
		if (!track) return;
		const observer = new ResizeObserver(measure);
		observer.observe(track);
		return () => observer.disconnect();
	});

	// When the row doesn't fit, keep the chosen letter in view (centred), e.g. arriving at ?letter=T on a phone.
	$effect(() => {
		const on = track?.querySelector<HTMLElement>('.on');
		if (!track || !on || track.scrollWidth <= track.clientWidth) return;
		track.scrollTo({ left: on.offsetLeft - (track.clientWidth - on.offsetWidth) / 2, behavior: data.letter ? 'smooth' : 'instant' });
	});

	const sorts = [
		{ value: 'popular', label: 'Most vibes' },
		{ value: 'mentions', label: 'Most mentions' },
		{ value: 'title', label: 'A–Z' }
	];

	function update(changes: Record<string, string | null>) {
		const params = new URLSearchParams(page.url.search);
		params.delete('page');
		for (const [k, v] of Object.entries(changes)) {
			if (v) params.set(k, v);
			else params.delete(k);
		}
		const qs = params.toString();
		return goto(qs ? `/books?${qs}` : '/books', { reset: false });
	}

	/** The index's own letter for a title: A–Z, or # when it starts with anything else. */
	const letterOf = (title: string) => (/^[a-z]/i.test(title) ? title[0].toUpperCase() : '#');

	// A–Z: the books under a heading per letter.
	const sections = $derived.by(() => {
		const groups: { letter: string; books: BookSummary[] }[] = [];
		for (const book of books.items) {
			const letter = letterOf(book.title);
			if (groups.at(-1)?.letter !== letter) groups.push({ letter, books: [] });
			groups.at(-1)!.books.push(book);
		}
		return groups;
	});
	const letterCount = $derived(new Map(data.letters?.map((l) => [l.label, l.count])));
	const shelfSize = $derived(data.letters ? data.letters.reduce((n, l) => n + l.count, 0) : books.total);
	const nextLetter = $derived(
		data.letter ? data.letters?.slice(data.letters.findIndex((l) => l.label === data.letter) + 1).find((l) => l.count > 0)?.label : undefined
	);

	async function jump(letter: string | null) {
		await update({ letter });
		// Jumped from further down: bring the top of the list up under the index, which sticks there.
		// (Measured from a spot just above it: a stuck element's own offset is where it's stuck.)
		const top = indexTop!.offsetTop - 60;
		if (window.scrollY > top) window.scrollTo({ top });
	}
</script>

<svelte:head><title>Books · Vibe Shelf</title></svelte:head>

<section class="hero container">
	<h1>The shelf</h1>
	<p class="muted">{shelfSize.toLocaleString()} books, ranked by how many different vibes readers matched them to.</p>
</section>

<section class="controls container">
	<form
		class="search"
		onsubmit={(e) => {
			e.preventDefault();
			update({ q: search.trim() || null, letter: null });
		}}
	>
		<input class="field" type="search" placeholder="Search title or author…" bind:value={search} />
	</form>
	<div class="sorts">
		{#each sorts as s (s.value)}
			<button class="btn" class:primary={data.sort === s.value} onclick={() => update({ sort: s.value === 'popular' ? null : s.value, letter: null })}
				>{s.label}</button
			>
		{/each}
	</div>
</section>

{#if data.letters}
	<div bind:this={indexTop}></div>
	<nav class="index" aria-label="Jump to letter">
		<div class="container">
			<div class="letters">
				<div class="track" class:fade-start={hidden.start} class:fade-end={hidden.end} bind:this={track} onscroll={measure}>
					<button class="all" class:on={!data.letter} onclick={() => jump(null)}>All</button>
					{#each data.letters as { label, count } (label)}
						<button
							class:on={data.letter === label}
							disabled={count === 0}
							title="{count.toLocaleString()} book{count === 1 ? '' : 's'}"
							aria-label="{label === '#' ? 'Other titles' : label}: {count} book{count === 1 ? '' : 's'}"
							aria-current={data.letter === label ? 'true' : undefined}
							onclick={() => jump(label)}>{label}</button
						>
					{/each}
				</div>
			</div>
		</div>
	</nav>
{/if}

{#snippet card(book: BookSummary, i: number)}
		<a class="book" href="/books/{book.id}">
			<div class="covers">
				<BookCover title={book.title} author={book.author} coverUrl={book.coverUrl} width={92} />
				<div class="vibes">
					{#each book.vibeImages.slice(0, 3) as src (src)}
						<img {src} alt="" loading="lazy" />
					{/each}
				</div>
			</div>
			<div class="text">
				{#if data.sort === 'popular' && i < 3}<span class="chip">#{i + 1}</span>{/if}
				<h3>{book.title}</h3>
				<div class="muted small">{book.author ?? 'Unknown author'}{book.firstPublishYear ? ` · ${book.firstPublishYear}` : ''}</div>
				<div class="small">
					<strong>{book.postCount}</strong> vibe{book.postCount === 1 ? '' : 's'} ·
					<strong>{book.mentionCount}</strong> mention{book.mentionCount === 1 ? '' : 's'}
				</div>
			</div>
		</a>
{/snippet}

<section class="container list">
	{#if books.items.length}
		<div class="grid">
			{#if data.sort === 'title'}
				{#each sections as section (section.letter)}
					<h2 class="heading">
						{section.letter}
						{#if letterCount.has(section.letter)}<span class="muted">{letterCount.get(section.letter)!.toLocaleString()}</span>{/if}
					</h2>
					{#each section.books as book, i (book.id)}{@render card(book, i)}{/each}
				{/each}
			{:else}
				{#each books.items as book, i (book.id)}{@render card(book, i)}{/each}
			{/if}
		</div>
		<InfiniteScroll list={books}>
			{#snippet end()}
				{#if nextLetter}
					<button class="btn" onclick={() => jump(nextLetter!)}>On to {nextLetter} →</button>
				{:else}
					<span class="muted">That's all {books.total.toLocaleString()} books.</span>
				{/if}
			{/snippet}
		</InfiniteScroll>
	{:else}
		<div class="empty">No books found.</div>
	{/if}
</section>

<style>
	.hero {
		padding-top: 44px;
		padding-bottom: 10px;
	}
	h1 {
		font-size: clamp(34px, 5vw, 52px);
	}
	.hero p {
		margin: 8px 0 0;
	}
	.controls {
		display: flex;
		flex-wrap: wrap;
		gap: 12px;
		justify-content: space-between;
		padding-top: 12px;
		padding-bottom: 22px;
	}
	.search {
		flex: 1 1 280px;
		max-width: 440px;
		display: flex;
	}
	.search input {
		flex: 1;
	}
	.sorts {
		display: flex;
		gap: 6px;
	}
	/* The A–Z index sticks under the header while the list scrolls. */
	.index {
		position: sticky;
		top: 60px;
		z-index: 5;
		padding: 8px 0;
		margin-bottom: 14px;
		background: color-mix(in srgb, var(--paper) 88%, transparent);
		backdrop-filter: blur(10px);
		-webkit-backdrop-filter: blur(10px);
	}
	.letters {
		padding: 5px;
		background: var(--card);
		border-radius: 999px;
		box-shadow: var(--shadow);
	}
	/* Fills the width when there's room; scrolls sideways when there isn't. */
	.track {
		position: relative; /* the buttons' offsetLeft is measured from here */
		display: flex;
		gap: 2px;
		overflow-x: auto;
		overscroll-behavior-x: contain;
		scrollbar-width: none;
		border-radius: 999px;
	}
	.track::-webkit-scrollbar {
		display: none;
	}
	.track.fade-start {
		mask-image: linear-gradient(to right, transparent, #000 40px);
	}
	.track.fade-end {
		mask-image: linear-gradient(to left, transparent, #000 40px);
	}
	.track.fade-start.fade-end {
		mask-image: linear-gradient(to right, transparent, #000 40px, #000 calc(100% - 40px), transparent);
	}
	.letters button {
		flex: 1 0 auto;
		min-width: 32px;
		height: 32px;
		padding: 0;
		border: none;
		border-radius: 999px;
		background: none;
		font-family: var(--serif);
		font-size: 15px;
		font-weight: 600;
		color: var(--ink);
		cursor: pointer;
		transition: background 0.15s, color 0.15s;
	}
	.letters button.all {
		flex: none;
		padding: 0 14px;
		font-family: var(--sans);
		font-size: 13px;
	}
	.letters button:hover:not(:disabled, .on) {
		background: var(--accent-soft);
		color: var(--accent);
	}
	.letters button.on {
		background: var(--ink);
		color: var(--paper);
	}
	.letters button:disabled {
		color: var(--ink-3);
		opacity: 0.45;
		cursor: default;
	}
	.heading {
		grid-column: 1 / -1;
		display: flex;
		align-items: baseline;
		gap: 10px;
		padding: 14px 2px 2px;
		font-size: 30px;
		color: var(--accent);
		border-bottom: 1px solid var(--line);
	}
	.heading:first-child {
		padding-top: 0;
	}
	.heading span {
		font-family: var(--sans);
		font-size: 13px;
		font-weight: 500;
	}
	@media (max-width: 560px) {
		.sorts .btn {
			padding: 6px 12px;
			font-size: 14px;
		}
		.grid {
			grid-template-columns: minmax(0, 1fr);
		}
		.hero {
			padding-top: 28px;
		}
	}
	.grid {
		display: grid;
		grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
		gap: 16px;
	}
	.book {
		display: flex;
		gap: 14px;
		padding: 14px;
		background: var(--card);
		border-radius: var(--radius);
		box-shadow: var(--shadow);
		text-decoration: none;
		transition: transform 0.2s;
	}
	@media (hover: hover) {
		.book:hover {
			transform: translateY(-2px);
		}
	}
	.covers {
		display: grid;
		gap: 6px;
		flex: none;
	}
	.vibes {
		display: grid;
		grid-template-columns: repeat(3, 1fr);
		gap: 3px;
		width: 92px;
	}
	.vibes img {
		width: 100%;
		aspect-ratio: 1;
		object-fit: cover;
		border-radius: 4px;
	}
	.text {
		display: grid;
		align-content: start;
		gap: 4px;
		min-width: 0;
	}
	.text .chip {
		justify-self: start;
	}
	h3 {
		font-size: 18px;
	}
	.small {
		font-size: 13px;
	}
</style>
