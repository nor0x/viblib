<script lang="ts">
	import { amazonEnabled, amazonUrl } from '#lib/amazon.js';
	import { cardRatio } from '#lib/api.js';
	import BookCover from '#lib/components/BookCover.svelte';
	import ImageCarousel from '#lib/components/ImageCarousel.svelte';
	import Mention from '#lib/components/Mention.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	const book = $derived(data.book);
	const searchUrl = $derived(
		`https://www.google.com/search?q=${encodeURIComponent(`${book.title} ${book.author ?? ''} book`)}`
	);
</script>

<svelte:head><title>{book.title} · VibLib</title></svelte:head>

<section class="container head">
	<div class="cover"><BookCover title={book.title} author={book.author} coverUrl={book.coverUrl} width={180} /></div>
	<div>
		<a class="back muted" href="/books">← The shelf</a>
		<h1>{book.title}</h1>
		<p class="author">{book.author ?? 'Unknown author'}{book.firstPublishYear ? ` · ${book.firstPublishYear}` : ''}</p>
		<p class="muted">
			Recommended {book.mentionCount} time{book.mentionCount === 1 ? '' : 's'} for
			{book.posts.length} different vibe{book.posts.length === 1 ? '' : 's'}.
		</p>
		<div class="links">
			{#if amazonEnabled}
				<a class="btn primary" href={amazonUrl(book.title, book.author)} target="_blank" rel="sponsored noopener">Find on Amazon ↗</a>
			{/if}
			{#if book.openLibraryUrl}<a class="btn" href={book.openLibraryUrl} target="_blank" rel="noreferrer">Open Library ↗</a>{/if}
			<a class="btn" href={searchUrl} target="_blank" rel="noreferrer">Search the web ↗</a>
		</div>
	</div>
</section>

<section class="container">
	<h2>Feels like…</h2>
	<div class="grid">
		{#each book.posts as { post, mentions } (post.id)}
			<article>
				<ImageCarousel
					images={post.images?.length ? post.images : [post.cover]}
					href="/vibes/{post.id}"
					label={post.title}
					ratio={cardRatio(post.cover)}
					total={post.imageCount}
				/>
				<div class="body">
					<a href="/vibes/{post.id}" class="title">{post.title}</a>
					<Mention mention={mentions[0]} href={null} />
				</div>
			</article>
		{/each}
	</div>
</section>

<style>
	.head {
		display: flex;
		gap: 32px;
		align-items: flex-end;
		padding-top: 36px;
		padding-bottom: 28px;
		flex-wrap: wrap;
	}
	.cover {
		width: 180px;
	}
	@media (max-width: 560px) {
		.head {
			gap: 20px;
			padding-top: 24px;
		}
		.cover {
			width: 120px;
		}
		.links {
			flex-wrap: wrap;
		}
	}
	.back {
		font-size: 13px;
		text-decoration: none;
	}
	h1 {
		font-size: clamp(30px, 4.5vw, 50px);
		margin: 8px 0 6px;
		max-width: 800px;
	}
	.author {
		font-size: 18px;
		margin: 0 0 8px;
	}
	.links {
		display: flex;
		gap: 8px;
		margin-top: 14px;
	}
	h2 {
		font-size: 24px;
		margin: 8px 0 16px;
	}
	.grid {
		columns: 4 250px;
		column-gap: 16px;
	}
	article {
		break-inside: avoid;
		margin-bottom: 16px;
		background: var(--card);
		border-radius: var(--radius);
		overflow: hidden;
		box-shadow: var(--shadow);
	}
	.body {
		padding: 10px 12px 12px;
		display: grid;
		gap: 8px;
	}
	.title {
		font-family: var(--serif);
		font-weight: 600;
		font-size: 16px;
		text-decoration: none;
	}
</style>
