<script lang="ts">
	import { goto } from '$app/navigation';
	import { page } from '$app/state';
	import BookCover from '#lib/components/BookCover.svelte';
	import Pager from '#lib/components/Pager.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	let search = $derived(data.q ?? '');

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
		goto(qs ? `/books?${qs}` : '/books', { reset: false });
	}
</script>

<svelte:head><title>Books · Vibe Shelf</title></svelte:head>

<section class="hero container">
	<h1>The shelf</h1>
	<p class="muted">{data.books.total.toLocaleString()} books, ranked by how many different vibes readers matched them to.</p>
</section>

<section class="controls container">
	<form
		class="search"
		onsubmit={(e) => {
			e.preventDefault();
			update({ q: search.trim() || null });
		}}
	>
		<input class="field" type="search" placeholder="Search title or author…" bind:value={search} />
	</form>
	<div class="sorts">
		{#each sorts as s (s.value)}
			<button class="btn" class:primary={data.sort === s.value} onclick={() => update({ sort: s.value === 'popular' ? null : s.value })}
				>{s.label}</button
			>
		{/each}
	</div>
</section>

<section class="container">
	{#if data.books.items.length}
		<div class="grid">
			{#each data.books.items as book, i (book.id)}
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
						{#if data.sort === 'popular' && data.books.page === 1 && i < 3}<span class="chip">#{i + 1}</span>{/if}
						<h3>{book.title}</h3>
						<div class="muted small">{book.author ?? 'Unknown author'}{book.firstPublishYear ? ` · ${book.firstPublishYear}` : ''}</div>
						<div class="small">
							<strong>{book.postCount}</strong> vibe{book.postCount === 1 ? '' : 's'} ·
							<strong>{book.mentionCount}</strong> mention{book.mentionCount === 1 ? '' : 's'}
						</div>
					</div>
				</a>
			{/each}
		</div>
		<Pager page={data.books.page} pageSize={data.books.pageSize} total={data.books.total} />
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
