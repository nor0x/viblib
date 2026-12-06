<script lang="ts">
	import { goto } from "$app/navigation";
	import { page } from "$app/state";
	import { innerWidth } from "svelte/reactivity/window";
	import { cardRatio, type PostSummary } from "#lib/api.js";
	import HeroWall from "#lib/components/HeroWall.svelte";
	import MoodboardIcon from "#lib/components/MoodboardIcon.svelte";
	import PostCard from "#lib/components/PostCard.svelte";
	import InfiniteScroll from "#lib/components/InfiniteScroll.svelte";
	import StatsTicker from "#lib/components/StatsTicker.svelte";
	import type { PageProps } from "./$types";

	let { data }: PageProps = $props();
	let search = $derived(data.q ?? "");
	const posts = $derived(data.posts);

	// Masonry in script rather than CSS columns: CSS columns would reshuffle every card each time
	// a page is appended. Up to 4 columns of at least 260px; the width starts as an estimate from
	// the window, so the grid has its height right away (Back restores the scroll position into it).
	const GAP = 18;
	let width = $state(Math.min(innerWidth.current ?? 1320, 1320) - 40);
	const columnCount = $derived(Math.max(1, Math.min(4, Math.floor((width + GAP) / (260 + GAP)))));

	/** Roughly how tall a card is at this column width: the image plus title, meta and covers. */
	function cardHeight(post: PostSummary, columnWidth: number) {
		const titleLines = Math.ceil(post.title.length / ((columnWidth - 28) / 8.5));
		return columnWidth * cardRatio(post.cover) + 26 + titleLines * 20 + 30 + (post.topBooks.length ? 72 : 0) + GAP;
	}

	// Each card goes to the shortest column, so cards read roughly left to right, row by row, and
	// cards already placed stay put when more arrive.
	const columns = $derived.by(() => {
		const columnWidth = (width - GAP * (columnCount - 1)) / columnCount;
		const cols = Array.from({ length: columnCount }, () => ({ height: 0, posts: [] as PostSummary[] }));
		for (const post of posts.items) {
			const shortest = cols.reduce((a, b) => (b.height < a.height - 1 ? b : a));
			shortest.posts.push(post);
			shortest.height += cardHeight(post, columnWidth);
		}
		return cols.map((c) => c.posts);
	});

	const sorts = [
		{ value: "new", label: "Newest" },
		{ value: "top", label: "Most loved" },
		{ value: "books", label: "Most books" },
		{ value: "discussed", label: "Most discussed" },
	];

	function update(changes: Record<string, string | null>) {
		const params = new URLSearchParams(page.url.search);
		params.delete("page");
		for (const [k, v] of Object.entries(changes)) {
			if (v) params.set(k, v);
			else params.delete(k);
		}
		const qs = params.toString();
		goto(qs ? `/?${qs}` : "/", { reset: false });
	}
</script>

<svelte:head><title>VibLib · books that feel like this</title></svelte:head>

<!-- Holds its height while loading so the page below doesn't jump. -->
<div class="ticker-slot">
	{#await data.detail then detail}
		{#if detail?.vibes}<StatsTicker stats={detail} />{/if}
	{/await}
</div>

<section class="hero">
	<div class="copy">
		<h1>Books that <em>feel</em> like this.</h1>
		<p>
			{data.stats.posts.toLocaleString()} moodboards from r/BooksThatFeelLikeThis
			and the
			{data.stats.books.toLocaleString()} books readers matched to them.
		</p>
		<a class="explore" href="/moodboard"><MoodboardIcon /> Full Moodboard</a>
	</div>
	<div class="wall">
		{#await data.wall then images}
			<HeroWall {images} />
		{/await}
		<div class="frost"></div>
		<div class="shade"></div>
	</div>
</section>

<section class="controls container">
	<form
		class="search"
		onsubmit={(e) => {
			e.preventDefault();
			if (search.trim())
				goto(`/search?q=${encodeURIComponent(search.trim())}`);
		}}
	>
		<input
			class="field"
			type="search"
			placeholder="Search moods, vibes or books: rainy, gothic, Piranesi…"
			bind:value={search}
		/>
	</form>
	<div class="sorts" role="tablist">
		{#each sorts as s (s.value)}
			<button
				class="btn"
				class:primary={data.sort === s.value}
				role="tab"
				aria-selected={data.sort === s.value}
				onclick={() =>
					update({ sort: s.value === "top" ? null : s.value })}
			>
				{s.label}
			</button>
		{/each}
	</div>
</section>

<section class="flairs container">
	<button
		class="chip-btn"
		class:on={!data.flair}
		onclick={() => update({ flair: null })}
	>
		All
	</button>
	{#each data.flairs as f (f.name)}
		<button
			class="chip-btn"
			class:on={data.flair === f.name}
			onclick={() => update({ flair: f.name })}
		>
			{f.name} <span>{f.count}</span>
		</button>
	{/each}
</section>

<section class="container">
	{#if posts.items.length}
		<div class="grid" bind:clientWidth={width} style:--columns={columnCount}>
			{#each columns as column, i (i)}
				<div class="column">
					{#each column as post (post.id)}
						<PostCard {post} />
					{/each}
				</div>
			{/each}
		</div>
		<InfiniteScroll list={posts}>
			{#snippet end()}
				<span class="muted">That's all {posts.total.toLocaleString()} vibes.</span>
			{/snippet}
		</InfiniteScroll>
	{:else}
		<div class="empty">
			{#if data.stats.posts === 0}
				No vibes yet. Run the ingest pipeline to fill the shelf.
			{:else}
				Nothing matches that vibe. Try another word.
			{/if}
		</div>
	{/if}
</section>

<style>
	/* Wide screens: the title on a brown band that fades out to the right, over a wall of
	   moodboard images. Phones: the title, then the wall below it. */
	.hero {
		--hero: #482e22;
		--hero-ink: var(--paper);
		--hero-em: var(--accent-soft);
		--soft: 48px;
		position: relative;
		height: clamp(500px, calc(100svh - 170px), 880px);
		overflow: hidden;
		isolation: isolate;
		background: var(--paper-2);
		/* Edge to edge, the bottom fading softly into the page. */
		mask-image: linear-gradient(to bottom, #000 calc(100% - var(--soft)), transparent);
	}
	:global([data-theme="dark"]) .hero {
		--hero: var(--accent-soft);
		--hero-ink: var(--ink);
		--hero-em: var(--accent);
	}
	.wall {
		position: absolute;
		inset: 0;
		z-index: -1;
	}
	.shade {
		position: absolute;
		inset: 0;
		pointer-events: none;
		/* Translucent even behind the title, so the wall drifts by underneath it. */
		background: linear-gradient(
			90deg,
			color-mix(in srgb, var(--hero) 84%, transparent) 0%,
			color-mix(in srgb, var(--hero) 78%, transparent) 30%,
			color-mix(in srgb, var(--hero) 60%, transparent) 44%,
			color-mix(in srgb, var(--hero) 28%, transparent) 58%,
			transparent 72%
		);
	}
	/* Blurs the images behind the title, easing off to sharp towards the open side. */
	.frost {
		position: absolute;
		inset: 0;
		pointer-events: none;
		/* Prefixed first: the minifier keeps only the last of the two. */
		-webkit-backdrop-filter: blur(7px);
		backdrop-filter: blur(7px);
		mask-image: linear-gradient(90deg, #000 34%, transparent 62%);
	}
	/* Covers the solid part of the band, so a click there doesn't land on a hidden image. */
	.copy {
		position: absolute;
		inset: 0 auto 0 0;
		width: 44%;
		display: flex;
		flex-direction: column;
		justify-content: center;
		align-items: flex-start;
		gap: 18px;
		padding: 40px 24px 40px clamp(28px, 5vw, 88px);
		color: var(--hero-ink);
	}
	h1 {
		font-size: clamp(46px, 5.6vw, 100px);
		line-height: 0.98;
		letter-spacing: -0.025em;
		text-wrap: balance;
	}
	h1 em {
		color: var(--hero-em);
	}
	.copy p {
		margin: 0;
		max-width: 30em;
		font-size: 17px;
		opacity: 0.85;
	}
	.explore {
		display: inline-flex;
		align-items: center;
		gap: 8px;
		margin-top: 6px;
		padding: 10px 18px;
		border-radius: 999px;
		border: 1px solid color-mix(in srgb, var(--hero-ink) 35%, transparent);
		background: color-mix(in srgb, var(--hero-ink) 10%, transparent);
		color: var(--hero-ink);
		font-weight: 500;
		text-decoration: none;
		transition: background 0.2s, border-color 0.2s;
	}
	.explore:hover {
		background: color-mix(in srgb, var(--hero-ink) 18%, transparent);
		border-color: var(--hero-ink);
	}
	/* Phones: the wall runs behind the title as well and carries on below it; the brown fades
	   out downwards instead of sideways. */
	@media (max-width: 760px) {
		.hero {
			--soft: 32px;
			display: grid;
			grid-template-rows: auto 340px;
			height: auto;
		}
		.copy {
			grid-area: 1 / 1;
			position: relative;
			inset: auto;
			width: auto;
			gap: 14px;
			padding: 36px 24px 24px;
		}
		h1 {
			font-size: clamp(40px, 12vw, 56px);
		}
		.copy p {
			font-size: 15px;
		}
		.wall {
			position: relative;
			/* Both rows: behind the title and below it. */
			grid-area: 1 / 1 / 3 / 2;
		}
		.frost {
			mask-image: linear-gradient(180deg, #000 42%, transparent 64%);
		}
		.shade {
			background: linear-gradient(
				180deg,
				color-mix(in srgb, var(--hero) 84%, transparent) 0%,
				color-mix(in srgb, var(--hero) 76%, transparent) 40%,
				color-mix(in srgb, var(--hero) 40%, transparent) 56%,
				transparent 72%
			);
		}
	}
	.ticker-slot {
		min-height: 48px;
		margin: 0 0 6px;
	}
	.controls {
		display: flex;
		flex-wrap: wrap;
		gap: 12px;
		align-items: center;
		justify-content: space-between;
		padding-top: 12px;
		padding-bottom: 12px;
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
		flex-wrap: wrap;
		gap: 6px;
	}
	/* Phones: one row of sort buttons you can swipe, like the genre chips below. */
	@media (max-width: 560px) {
		.sorts {
			flex-wrap: nowrap;
			overflow-x: auto;
			scrollbar-width: none;
			margin: 0 -20px;
			padding: 0 20px;
		}
		.sorts .btn {
			flex: none;
			padding: 6px 12px;
			font-size: 14px;
		}
	}
	.flairs {
		display: flex;
		gap: 6px;
		overflow-x: auto;
		padding-bottom: 18px;
		scrollbar-width: none;
	}
	.chip-btn {
		flex: none;
		border: 1px solid var(--line);
		background: transparent;
		border-radius: 999px;
		padding: 4px 12px;
		font-size: 13px;
		cursor: pointer;
		color: var(--ink-2);
	}
	.chip-btn span {
		color: var(--ink-3);
		margin-left: 2px;
	}
	.chip-btn.on {
		background: var(--accent-soft);
		border-color: var(--accent-soft);
		color: var(--accent);
		font-weight: 600;
	}
	.grid {
		display: grid;
		grid-template-columns: repeat(var(--columns), minmax(0, 1fr));
		gap: 18px;
		align-items: start;
	}
</style>
