<script lang="ts">
	import { goto } from '$app/navigation';
	import BookCover from '#lib/components/BookCover.svelte';
	import PostCard from '#lib/components/PostCard.svelte';
	import NsfwToggle from '#lib/components/NsfwToggle.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	let input = $derived(data.q);
	let timer: ReturnType<typeof setTimeout> | undefined;

	const result = $derived(data.result);

	function search(q: string, vibes?: number) {
		clearTimeout(timer);
		const params = new URLSearchParams();
		if (q.trim()) params.set('q', q.trim());
		if (vibes && vibes > 24) params.set('vibes', String(vibes));
		const qs = params.toString();
		// replace + reset:false: typing doesn't fill the history or move focus and scroll.
		return goto(qs ? `/search?${qs}` : '/search', { replace: true, reset: false });
	}

	function onInput() {
		clearTimeout(timer);
		timer = setTimeout(() => search(input), 300);
	}

	// "Piranesi" names a book and leads with it; "rainy" is a mood and leads with the moods.
	const titleFirst = $derived(result?.booksFirst ?? false);
</script>

<svelte:head><title>{data.q ? `${data.q} · Search` : 'Search'} · Vibe Shelf</title></svelte:head>

<section class="container top">
	<form
		class="search"
		role="search"
		onsubmit={(e) => {
			e.preventDefault();
			search(input);
		}}
	>
		<!-- svelte-ignore a11y_autofocus -->
		<input
			class="field"
			type="search"
			placeholder="Search moods, vibes or books…"
			aria-label="Search moods, vibes or books"
			bind:value={input}
			oninput={onInput}
			autofocus={!data.q}
			enterkeyhint="search"
		/>
	</form>

	{#if !result || (result.vibeCount === 0 && result.books.length === 0)}
		{#if result}
			<p class="nothing">Nothing matches “{result.query}”. Try a mood:</p>
		{:else}
			<h1>What does it feel like?</h1>
			<p class="muted lede">Search a mood (“rainy”, “dark academia”), a vibe, or a book you love.</p>
		{/if}
		<div class="moods">
			{#each data.moods as mood (mood.term)}
				<a class="mood" href="/search?q={encodeURIComponent(mood.term)}" onclick={() => (input = mood.term)}>
					{mood.term} <span>{mood.count}</span>
				</a>
			{/each}
		</div>
		<div class="nsfw-row"><NsfwToggle /></div>
	{:else}
		<div class="nsfw-row"><NsfwToggle /></div>
	{/if}
</section>

{#if result && (result.vibeCount > 0 || result.books.length > 0)}
	{#snippet titles()}
		{#if result.books.length}
			<section class="container section">
				<h2>Books matching “{result.query}”</h2>
				<div class="titles">
					{#each result.books as book (book.id)}
						<a class="title-row" href="/books/{book.id}">
							<BookCover title={book.title} author={book.author} coverUrl={book.coverUrl} width={44} />
							<span>
								<strong>{book.title}</strong>
								<span class="muted">{book.author ?? 'Unknown author'} · {book.postCount} vibe{book.postCount === 1 ? '' : 's'}</span>
							</span>
						</a>
					{/each}
				</div>
			</section>
		{/if}
	{/snippet}

	{#if titleFirst}{@render titles()}{/if}

	{#if result.moodBooks.length}
		<section class="container section">
			<h2>Books that feel like {result.similarTo ? result.similarTo.title : `“${result.query}”`}</h2>
			<p class="muted sub">
				{result.similarTo ? 'Recommended alongside it in the most vibes.' : 'Recommended most often for the matching vibes.'}
			</p>
			<div class="shelf">
				{#each result.moodBooks as { book, matchingVibes } (book.id)}
					<a class="shelf-book" href="/books/{book.id}">
						<BookCover title={book.title} author={book.author} coverUrl={book.coverUrl} width={112} />
						<strong>{book.title}</strong>
						<span class="muted">{book.author ?? 'Unknown author'}</span>
						<span class="chip">{matchingVibes} {result.similarTo ? 'shared ' : ''}vibe{matchingVibes === 1 ? '' : 's'}</span>
					</a>
				{/each}
			</div>
		</section>
	{/if}

	{#if result.vibeCount > 0}
		<section class="container section">
			<h2>{result.vibeCount} vibe{result.vibeCount === 1 ? '' : 's'}</h2>
			<div class="grid">
				{#each result.vibes as post (post.id)}
					<PostCard {post} />
				{/each}
			</div>
			{#if result.vibes.length < result.vibeCount}
				<div class="more">
					<button class="btn" onclick={() => search(result.query, result.vibes.length + 24)}>
						Show more ({result.vibeCount - result.vibes.length} left)
					</button>
				</div>
			{/if}
		</section>
	{/if}

	{#if !titleFirst}{@render titles()}{/if}
{/if}

<style>
	.top {
		padding-top: 28px;
	}
	.search {
		display: flex;
		max-width: 640px;
	}
	.search input {
		flex: 1;
		padding: 12px 18px;
		font-size: 17px;
	}
	h1 {
		font-size: clamp(30px, 5vw, 46px);
		margin-top: 32px;
	}
	.lede {
		margin: 8px 0 20px;
		font-size: 16px;
	}
	.nothing {
		margin: 24px 0 12px;
		color: var(--ink-2);
	}
	.moods {
		display: flex;
		flex-wrap: wrap;
		gap: 8px;
		max-width: 900px;
	}
	.mood {
		padding: 6px 14px;
		border-radius: 999px;
		border: 1px solid var(--line);
		background: var(--card);
		text-decoration: none;
		font-size: 14px;
	}
	.mood span {
		color: var(--ink-3);
		margin-left: 2px;
		font-size: 12px;
	}
	.mood:hover {
		border-color: var(--accent);
	}
	.nsfw-row {
		margin-top: 14px;
	}
	.section {
		padding-top: 28px;
	}
	h2 {
		font-size: 24px;
	}
	.sub {
		margin: 4px 0 0;
		font-size: 14px;
	}
	.shelf {
		display: flex;
		gap: 16px;
		overflow-x: auto;
		padding: 14px 20px 10px;
		margin: 0 -20px;
		scroll-snap-type: x proximity;
		/* Snap to the padded edge, not the screen edge. */
		scroll-padding-inline: 20px;
		scrollbar-width: thin;
	}
	.shelf-book {
		flex: none;
		width: 112px;
		display: grid;
		gap: 4px;
		align-content: start;
		text-decoration: none;
		font-size: 13px;
		line-height: 1.3;
		scroll-snap-align: start;
	}
	.shelf-book strong {
		font-family: var(--serif);
		font-size: 14px;
		margin-top: 4px;
	}
	.shelf-book .chip {
		justify-self: start;
		margin-top: 2px;
	}
	.grid {
		columns: 4 260px;
		column-gap: 18px;
		margin-top: 14px;
	}
	.more {
		display: flex;
		justify-content: center;
		padding: 8px 0;
	}
	.titles {
		display: grid;
		grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
		gap: 10px;
		margin-top: 14px;
	}
	.title-row {
		display: flex;
		gap: 12px;
		align-items: center;
		padding: 10px;
		border-radius: 12px;
		background: var(--card);
		box-shadow: var(--shadow);
		text-decoration: none;
		min-width: 0;
	}
	.title-row > span {
		display: grid;
		min-width: 0;
		font-size: 13px;
	}
	.title-row strong {
		font-family: var(--serif);
		font-size: 15px;
		overflow: hidden;
		text-overflow: ellipsis;
		white-space: nowrap;
	}
	@media (max-width: 560px) {
		.top {
			padding-top: 16px;
		}
		.titles {
			grid-template-columns: minmax(0, 1fr);
		}
	}
</style>
