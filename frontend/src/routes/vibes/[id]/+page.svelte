<script lang="ts">
	import { redditCommentUrl, timeAgo } from '#lib/api.js';
	import BookCover from '#lib/components/BookCover.svelte';
	import Mention from '#lib/components/Mention.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();
	const post = $derived(data.post);

	let selected = $state(0);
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

	function onKey(e: KeyboardEvent) {
		if (!lightbox) return;
		if (e.key === 'Escape') lightbox = false;
		if (e.key === 'ArrowRight') selected = (selected + 1) % post.images.length;
		if (e.key === 'ArrowLeft') selected = (selected - 1 + post.images.length) % post.images.length;
	}
</script>

<svelte:window onkeydown={onKey} />
<svelte:head><title>{post.title} · Vibe Shelf</title></svelte:head>

<div class="container layout">
	<section class="gallery">
		{#if image}
			<button class="main" onclick={() => (lightbox = true)} aria-label="Enlarge image">
				<img src={image.url} alt={image.caption ?? post.title} />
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
	<div class="lightbox" role="presentation" onclick={() => (lightbox = false)}>
		<img src={image.url} alt={image.caption ?? post.title} />
		{#if post.images.length > 1}<span class="hint">← → to browse · Esc to close</span>{/if}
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
		display: block;
		width: 100%;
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
		grid-template-columns: 22px 64px 1fr;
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
	.hint {
		position: fixed;
		bottom: 18px;
		color: #ccc;
		font-size: 13px;
	}
	@media (max-width: 860px) {
		.layout {
			grid-template-columns: 1fr;
		}
		.gallery {
			position: static;
		}
	}
</style>
