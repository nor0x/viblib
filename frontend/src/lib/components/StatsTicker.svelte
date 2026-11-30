<script lang="ts">
	import { compactNumber, usd, type StatsDetail } from '#lib/api.js';

	let { stats }: { stats: StatsDetail } = $props();

	// Counts read "1,234 books"; the rest read "most recommended Piranesi".
	const items = $derived(
		[
			count(stats.vibes, 'vibes'),
			count(stats.books, 'books'),
			count(stats.recommendations, 'recommendations'),
			count(stats.images, 'images'),
			count(stats.comments, 'comments read'),
			count(stats.authors, 'authors'),
			count(stats.commenters, 'readers chiming in'),
			stats.llm.calls ? { value: compactNumber(stats.llm.inputTokens + stats.llm.outputTokens), label: 'LLM tokens', counted: true } : null,
			stats.llm.costUsd ? { value: usd(stats.llm.costUsd), label: 'in API costs', counted: true } : null,
			{ value: stats.mostRecommended?.title, label: 'most recommended', counted: false },
			{ value: since(stats.firstVibeAt), label: 'vibes going back to', counted: false }
		].filter((i): i is { value: string; label: string; counted: boolean } => !!i?.value)
	);
	const summary = $derived(items.map((i) => (i.counted ? `${i.value} ${i.label}` : `${i.label}: ${i.value}`)).join(', '));

	function count(n: number, label: string) {
		return n ? { value: n.toLocaleString(), label, counted: true } : null;
	}

	function since(iso: string | null) {
		return iso ? new Date(iso).toLocaleDateString('en', { month: 'short', year: 'numeric', timeZone: 'UTC' }) : undefined;
	}

	// One copy of the items has to be at least as wide as the screen; the track holds two
	// copies and slides by exactly one, so the loop has no visible seam.
	let viewport = $state(0);
	let setWidth = $state(0);
	const repeats = $derived(setWidth ? Math.max(1, Math.ceil(viewport / setWidth)) : 1);
	// Same reading speed at any width: about 40px a second.
	const duration = $derived(`${Math.max(20, (setWidth * repeats) / 40)}s`);
</script>

{#snippet set()}
	{#each items as item (item.label)}
		<span class="item">
			{#if item.counted}
				<strong>{item.value}</strong> <span class="label">{item.label}</span>
			{:else}
				<span class="label">{item.label}</span> <em>{item.value}</em>
			{/if}
		</span>
		<span class="sep">✦</span>
	{/each}
	<span class="item more">see all stats →</span>
	<span class="sep">✦</span>
{/snippet}

<a class="ticker" href="/stats" aria-label="Stats: {summary}. See all stats." bind:clientWidth={viewport}>
	<div class="track" style:--duration={duration} aria-hidden="true">
		{#each [0, 1] as copy (copy)}
			<div class="group">
				{#each { length: repeats }, r (r)}
					{#if copy === 0 && r === 0}
						<div class="set" bind:clientWidth={setWidth}>{@render set()}</div>
					{:else}
						<div class="set">{@render set()}</div>
					{/if}
				{/each}
			</div>
		{/each}
	</div>
</a>

<style>
	.ticker {
		display: block;
		overflow: hidden;
		border-block: 1px solid var(--line);
		background: var(--card);
		text-decoration: none;
		/* Items fade in and out at the edges instead of being cut off. */
		mask-image: linear-gradient(90deg, transparent, #000 6%, #000 94%, transparent);
	}
	.ticker:focus-visible {
		outline: 2px solid var(--accent);
		outline-offset: -2px;
	}
	.track {
		display: flex;
		width: max-content;
		animation: slide var(--duration) linear infinite;
	}
	.ticker:hover .track,
	.ticker:focus-visible .track {
		animation-play-state: paused;
	}
	.group,
	.set {
		display: flex;
		flex: none;
	}
	/* Fixed line height, so items with and without the bigger serif numbers line up. */
	.item {
		padding: 11px 0;
		white-space: nowrap;
		font-size: 14px;
		line-height: 26px;
	}
	strong,
	em {
		font-family: var(--serif);
		font-size: 17px;
		font-weight: 600;
		color: var(--ink);
	}
	em {
		font-style: italic;
	}
	.label {
		color: var(--ink-2);
	}
	.sep {
		align-self: center;
		padding: 0 22px;
		color: var(--accent);
		font-size: 12px;
	}
	.more {
		color: var(--accent);
		font-weight: 500;
	}
	.ticker:hover .label {
		color: var(--ink);
	}
	@keyframes slide {
		to {
			transform: translateX(-50%);
		}
	}
	/* No motion: the items sit still and can be scrolled sideways. */
	@media (prefers-reduced-motion: reduce) {
		.ticker {
			overflow-x: auto;
			scrollbar-width: none;
		}
		.track {
			animation: none;
		}
		.group + .group {
			display: none;
		}
	}
</style>
