<script lang="ts">
	import { goto } from "$app/navigation";
	import { page } from "$app/state";
	import PostCard from "#lib/components/PostCard.svelte";
	import Pager from "#lib/components/Pager.svelte";
	import StatsTicker from "#lib/components/StatsTicker.svelte";
	import type { PageProps } from "./$types";

	let { data }: PageProps = $props();
	let search = $derived(data.q ?? "");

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

<!-- Holds its height while loading so the page below doesn't jump. -->
<div class="ticker-slot">
	{#await data.detail then detail}
		{#if detail?.vibes}<StatsTicker stats={detail} />{/if}
	{/await}
</div>

<section class="hero container">
	<h1>Books that <em>feel</em> like this.</h1>
	<p class="muted">
		{data.stats.posts.toLocaleString()} moodboards from r/BooksThatFeelLikeThis
		and the
		{data.stats.books.toLocaleString()} books readers matched to them.
	</p>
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
	{#if data.posts.items.length}
		<div class="grid">
			{#each data.posts.items as post (post.id)}
				<PostCard {post} />
			{/each}
		</div>
		<Pager
			page={data.posts.page}
			pageSize={data.posts.pageSize}
			total={data.posts.total}
		/>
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
	.hero {
		padding-top: 44px;
		padding-bottom: 18px;
	}
	h1 {
		font-size: clamp(34px, 5vw, 56px);
	}
	h1 em {
		color: var(--accent);
	}
	.hero p {
		margin: 10px 0 0;
		font-size: 16px;
	}
	.ticker-slot {
		min-height: 48px;
		margin: 8px 0 6px;
		margin-top: 0;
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
		.hero {
			padding-top: 28px;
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
		columns: 4 260px;
		column-gap: 18px;
	}
</style>
