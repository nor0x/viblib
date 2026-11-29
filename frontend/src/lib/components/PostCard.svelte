<script lang="ts">
	import type { PostSummary } from '#lib/api.js';
	import BookCover from './BookCover.svelte';
	import ImageCarousel from './ImageCarousel.svelte';

	let { post }: { post: PostSummary } = $props();

	const ratio = $derived(
		post.cover.width && post.cover.height ? Math.min(Math.max(post.cover.height / post.cover.width, 0.6), 1.6) : 1.25
	);
	const images = $derived(post.images?.length ? post.images : [post.cover]);
</script>

<article class="card">
	<ImageCarousel {images} href="/vibes/{post.id}" label={post.title} {ratio} total={post.imageCount} />
	<a class="body" href="/vibes/{post.id}">
		<h3>{post.title}</h3>
		<div class="meta">
			{#if post.over18}<span class="chip nsfw" title="Marked NSFW on Reddit">NSFW</span>{/if}
			{#if post.flair && post.flair !== 'None/Any'}<span class="chip">{post.flair}</span>{/if}
			<span class="muted">▲ {post.score.toLocaleString()}</span>
			<span class="muted">{post.bookCount} book{post.bookCount === 1 ? '' : 's'}</span>
		</div>
		{#if post.topBooks.length}
			<div class="books">
				{#each post.topBooks as book (book.id)}
					<BookCover title={book.title} author={book.author} coverUrl={book.coverUrl} width={40} />
				{/each}
				<span class="names muted">{post.topBooks.map((b) => b.title).slice(0, 2).join(' · ')}</span>
			</div>
		{/if}
	</a>
</article>

<style>
	.card {
		display: block;
		break-inside: avoid;
		margin-bottom: 18px;
		background: var(--card);
		border-radius: var(--radius);
		overflow: hidden;
		box-shadow: var(--shadow);
		transition: transform 0.2s ease, box-shadow 0.2s ease;
	}
	/* No lift on touch screens, where :hover sticks after a tap. */
	@media (hover: hover) {
		.card:hover {
			transform: translateY(-3px);
		}
	}
	.body {
		text-decoration: none;
		padding: 12px 14px 14px;
		display: grid;
		gap: 8px;
	}
	h3 {
		font-size: 17px;
	}
	.meta {
		display: flex;
		flex-wrap: wrap;
		align-items: center;
		gap: 10px;
		font-size: 13px;
	}
	.nsfw {
		background: #b3261e;
		color: #fff;
	}
	.books {
		display: flex;
		align-items: center;
		gap: 6px;
		padding-top: 4px;
	}
	.names {
		font-size: 12px;
		line-height: 1.3;
		margin-left: 4px;
		overflow: hidden;
		display: -webkit-box;
		-webkit-line-clamp: 2;
		line-clamp: 2;
		-webkit-box-orient: vertical;
	}
</style>
