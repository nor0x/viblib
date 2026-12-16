<script lang="ts">
	import { page } from '$app/state';
	import { amazonEnabled, amazonUrl } from '#lib/amazon.js';
	import { redditCommentUrl, timeAgo } from '#lib/api.js';
	import BookCover from '#lib/components/BookCover.svelte';
	import Mention from '#lib/components/Mention.svelte';
	import { swipe } from '#lib/swipe.js';
	import { fade } from 'svelte/transition';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	const post = $derived(data.post);

	let selected = $state(0);
	// Start on the image clicked in the grid (?image=n), and start over when moving to another post.
	$effect.pre(() => {
		const n = Number(page.url.searchParams.get('image'));
		selected = Number.isInteger(n) && n > 0 && n < post.images.length ? n : 0;
	});
	let lightbox = $state(false);
	let expanded = $state<Record<number, boolean>>({});

	const image = $derived(post.images[selected] ?? post.images[0]);
	// extractedWith is "heuristic", "claude:<model>" or "openai:<model>".
	const extractedBy = $derived.by(() => {
		const [kind, model] = (post.extractedWith ?? 'heuristic').split(':');
		if (kind === 'claude') return `by Claude (${model})`;
		if (kind === 'openai') return `by OpenAI ${model}`;
		return 'with text heuristics';
	});

	const next = () => (selected = (selected + 1) % post.images.length);
	const prev = () => (selected = (selected - 1 + post.images.length) % post.images.length);

	function onKey(e: KeyboardEvent) {
		if (!lightbox) return;
		if (e.key === 'Escape') lightbox = false;
		if (e.key === 'ArrowRight') next();
		if (e.key === 'ArrowLeft') prev();
	}
</script>

<svelte:window onkeydown={onKey} />
<svelte:head><title>{post.title} · VibLib</title></svelte:head>

<div class="container layout">
	<section class="gallery">
		{#if image}
			<button class="main" onclick={() => (lightbox = true)} aria-label="Enlarge image" use:swipe={{ next, prev }}>
				{#key image.url}
					<img src={image.url} alt={image.caption ?? post.title} in:fade={{ duration: 180 }} />
				{/key}
				{#if post.images.length > 1}
					<span class="counter" aria-hidden="true">{selected + 1}/{post.images.length}</span>
				{/if}
			</button>
		{/if}
		{#if post.images.length > 1}
			<div class="thumbs">
				{#each post.images as img, i (img.url)}
					<button class:on={i === selected} onclick={() => (selected = i)} aria-label="Show image {i + 1}">
						<img src={img.url} alt="" loading="lazy" />
					</button>
				{/each}
			</div>
		{/if}
	</section>

	<section class="info">
		<a class="back muted" href="/">← All vibes</a>
		<h1>{post.title}</h1>
		<div class="meta">
			{#if post.over18}<span class="chip nsfw" title="Marked NSFW on Reddit">NSFW</span>{/if}
			{#if post.flair && post.flair !== 'None/Any'}
				<a class="chip" href="/?flair={encodeURIComponent(post.flair)}">{post.flair}</a>
			{/if}
			<span class="muted">▲ {post.score.toLocaleString()}</span>
			<span class="muted">{post.numComments} comments</span>
			<span class="muted">u/{post.author ?? '[deleted]'} · {timeAgo(post.createdUtc)}</span>
			<a class="muted" href={post.permalink} target="_blank" rel="noreferrer">Open thread ↗</a>
		</div>
		{#if post.selfText}<p class="self">{post.selfText}</p>{/if}

		<h2>
			{post.books.length} book{post.books.length === 1 ? '' : 's'} recommended
		</h2>
		<p class="how muted">
			Ranked by how many readers suggested each one, weighted by their comments' upvotes. Extracted
			{extractedBy} and matched to Open Library.
		</p>

		{#if post.books.length === 0}
			<div class="empty">No book recommendations found in this thread yet.</div>
		{/if}

		<ol class="books">
			{#each post.books as entry, i (entry.book.id)}
				<li>
					<span class="rank">{i + 1}</span>
					<a href="/books/{entry.book.id}">
						<BookCover title={entry.book.title} author={entry.book.author} coverUrl={entry.book.coverUrl} width={64} />
					</a>
					<div class="book">
						<a class="title" href="/books/{entry.book.id}">{entry.book.title}</a>
						<div class="muted small">
							{entry.book.author ?? 'Unknown author'}{entry.firstPublishYear ? ` · ${entry.firstPublishYear}` : ''}
							{#if amazonEnabled}
								· <a class="buy" href={amazonUrl(entry.book.title, entry.book.author)} target="_blank" rel="sponsored noopener">Amazon ↗</a>
							{/if}
						</div>
						<div class="votes small">
							<strong>{entry.mentions}</strong> reader{entry.mentions === 1 ? '' : 's'} ·
							<strong>{entry.votes - entry.mentions}</strong> upvotes
							{#if entry.confidence < 0.7}<span class="unsure" title="Matched from a loose mention; may be wrong">· loose match</span>{/if}
						</div>
						<Mention mention={entry.comments[0]} href={redditCommentUrl(post.permalink, entry.comments[0].commentId)} />
						{#if entry.comments.length > 1}
							{#if expanded[entry.book.id]}
								{#each entry.comments.slice(1) as m (m.commentId)}
									<Mention mention={m} href={redditCommentUrl(post.permalink, m.commentId)} />
								{/each}
							{:else}
								<button class="more" onclick={() => (expanded[entry.book.id] = true)}>
									+ {entry.comments.length - 1} more mention{entry.comments.length > 2 ? 's' : ''}
								</button>
							{/if}
						{/if}
					</div>
				</li>
			{/each}
		</ol>
	</section>
</div>

{#if lightbox && image}
	<div class="lightbox" role="presentation" onclick={() => (lightbox = false)} use:swipe={{ next, prev }}>
		<img src={image.url} alt={image.caption ?? post.title} />
		<button class="close" onclick={() => (lightbox = false)} aria-label="Close">×</button>
		{#if post.images.length > 1}
			<span class="hint">{selected + 1}/{post.images.length} · swipe or ← → to browse</span>
		{/if}
	</div>
{/if}

<style>
	.layout {
		display: grid;
		grid-template-columns: minmax(0, 1.1fr) minmax(0, 1fr);
		gap: 36px;
		padding-top: 28px;
		align-items: start;
	}
	.gallery {
		position: sticky;
		top: 80px;
	}
	.main {
		position: relative;
		display: block;
		width: 100%;
		/* Sideways swipes change the image; vertical ones still scroll the page. */
		touch-action: pan-y;
		padding: 0;
		border: 0;
		background: var(--paper-2);
		border-radius: var(--radius);
		overflow: hidden;
		cursor: zoom-in;
		box-shadow: var(--shadow);
	}
	.main img {
		display: block;
		width: 100%;
		max-height: calc(100vh - 220px);
		object-fit: contain;
	}
	.counter {
		position: absolute;
		top: 10px;
		right: 10px;
		padding: 2px 8px;
		border-radius: 999px;
		background: rgb(0 0 0 / 0.55);
		color: #fff;
		font-size: 12px;
		font-weight: 600;
		font-variant-numeric: tabular-nums;
	}
	.thumbs {
		display: flex;
		gap: 8px;
		margin-top: 10px;
		overflow-x: auto;
		padding-bottom: 4px;
	}
	.thumbs button {
		flex: none;
		width: 72px;
		height: 72px;
		padding: 0;
		border: 2px solid transparent;
		border-radius: 10px;
		overflow: hidden;
		cursor: pointer;
		opacity: 0.7;
		background: none;
	}
	.thumbs button.on {
		border-color: var(--accent);
		opacity: 1;
	}
	.thumbs img {
		width: 100%;
		height: 100%;
		object-fit: cover;
	}
	.back {
		font-size: 13px;
		text-decoration: none;
	}
	h1 {
		font-size: clamp(28px, 3.4vw, 40px);
		margin: 8px 0 12px;
	}
	.meta {
		display: flex;
		flex-wrap: wrap;
		gap: 12px;
		align-items: center;
		font-size: 13px;
	}
	.nsfw {
		background: #b3261e;
		color: #fff;
	}
	.self {
		white-space: pre-line;
		margin: 16px 0 0;
		color: var(--ink-2);
	}
	h2 {
		font-size: 22px;
		margin-top: 28px;
	}
	.how {
		font-size: 13px;
		margin: 4px 0 14px;
	}
	.books {
		list-style: none;
		padding: 0;
		margin: 0;
		display: grid;
		gap: 4px;
	}
	.books li {
		display: grid;
		grid-template-columns: 22px 64px minmax(0, 1fr);
		gap: 14px;
		padding: 14px 0;
		border-top: 1px solid var(--line);
	}
	.rank {
		font-family: var(--serif);
		font-size: 18px;
		color: var(--ink-3);
		text-align: right;
	}
	.book {
		display: grid;
		/* minmax(0, …) so long usernames or links in a quote wrap instead of widening the page. */
		grid-template-columns: minmax(0, 1fr);
		gap: 6px;
		min-width: 0;
	}
	.title {
		font-family: var(--serif);
		font-size: 18px;
		font-weight: 600;
		text-decoration: none;
	}
	.title:hover {
		color: var(--accent);
	}
	.small {
		font-size: 13px;
	}
	.buy {
		color: inherit;
	}
	.buy:hover {
		color: var(--accent);
	}
	.unsure {
		color: var(--ink-3);
	}
	.more {
		justify-self: start;
		border: 0;
		background: none;
		color: var(--accent);
		cursor: pointer;
		padding: 0;
		font-size: 13px;
		font-weight: 500;
	}
	.lightbox {
		position: fixed;
		inset: 0;
		z-index: 50;
		background: rgb(10 8 6 / 0.92);
		display: grid;
		place-items: center;
		cursor: zoom-out;
	}
	.lightbox img {
		max-width: 94vw;
		max-height: 90vh;
		object-fit: contain;
	}
	.lightbox {
		touch-action: pan-y;
	}
	.close {
		position: fixed;
		top: max(12px, env(safe-area-inset-top));
		right: 12px;
		width: 44px;
		height: 44px;
		border: 0;
		border-radius: 50%;
		background: rgb(255 255 255 / 0.15);
		color: #fff;
		font-size: 28px;
		line-height: 1;
		cursor: pointer;
	}
	.hint {
		position: fixed;
		bottom: max(18px, env(safe-area-inset-bottom));
		color: #ccc;
		font-size: 13px;
	}
	@media (max-width: 860px) {
		.layout {
			/* minmax(0, …): a plain 1fr track grows to fit the thumbnail strip and pushes the whole
			   page wider than the phone. */
			grid-template-columns: minmax(0, 1fr);
			gap: 24px;
			padding-top: 16px;
		}
		.gallery {
			position: static;
		}
		.main img {
			max-height: 70svh;
		}
	}
	@media (max-width: 420px) {
		.books li {
			grid-template-columns: 18px 52px minmax(0, 1fr);
			gap: 10px;
		}
		.title {
			font-size: 17px;
		}
	}
</style>
