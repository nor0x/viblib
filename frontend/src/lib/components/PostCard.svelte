<script lang="ts">
	import type { PostSummary } from '#lib/api.js';
	import BookCover from './BookCover.svelte';

	let { post }: { post: PostSummary } = $props();

	const ratio = $derived(
		post.cover.width && post.cover.height ? Math.min(Math.max(post.cover.height / post.cover.width, 0.6), 1.6) : 1.25
	);
</script>

<a class="card" href="/vibes/{post.id}">
	<div class="image" style:aspect-ratio="1 / {ratio}">
		<img src={post.cover.url} alt={post.title} loading="lazy" />
		{#if post.imageCount > 1}
			<span class="count" aria-label="{post.imageCount} images">▦ {post.imageCount}</span>
		{/if}
	</div>
	<div class="body">
		<h3>{post.title}</h3>
		<div class="meta">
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
	</div>
</a>

<style>
	.card {
		display: block;
		break-inside: avoid;
		margin-bottom: 18px;
		background: var(--card);
		border-radius: var(--radius);
		overflow: hidden;
		box-shadow: var(--shadow);
		text-decoration: none;
		transition: transform 0.2s ease, box-shadow 0.2s ease;
	}
	.card:hover {
		transform: translateY(-3px);
	}
	.image {
		position: relative;
		background: var(--paper-2);
	}
	img {
		width: 100%;
		height: 100%;
		object-fit: cover;
		display: block;
	}
	.count {
		position: absolute;
		top: 10px;
		right: 10px;
		padding: 2px 8px;
		border-radius: 999px;
		background: rgb(0 0 0 / 0.55);
		color: #fff;
		font-size: 12px;
		font-weight: 600;
	}
	.body {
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
