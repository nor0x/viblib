<script lang="ts">
	import type { Snippet } from 'svelte';
	import type { PagedList } from '#lib/paged.svelte.js';

	/** `end` is shown below the last page. */
	let { list, end }: { list: Pick<PagedList<never>, 'loading' | 'failed' | 'done' | 'more'>; end?: Snippet } = $props();
	let sentinel = $state<HTMLElement>();

	$effect(() => {
		// Observed afresh after every load: an observer only reports changes, and when a page is too
		// short to push the sentinel out of reach, the next one should load straight away.
		if (!sentinel || list.loading || list.failed || list.done) return;
		const observer = new IntersectionObserver((entries) => entries[0].isIntersecting && list.more(), {
			// Start loading well before the reader gets to the bottom.
			rootMargin: '0px 0px 1600px 0px'
		});
		observer.observe(sentinel);
		return () => observer.disconnect();
	});
</script>

<div class="more" bind:this={sentinel}>
	{#if list.failed}
		<button class="btn" onclick={() => list.more()}>Couldn't load more. Try again</button>
	{:else if list.loading}
		<span class="spinner" aria-hidden="true"></span><span class="muted">Loading more…</span>
	{:else if list.done}
		{@render end?.()}
	{/if}
</div>

<style>
	.more {
		display: flex;
		align-items: center;
		justify-content: center;
		gap: 10px;
		min-height: 72px;
		padding: 16px 0 8px;
		font-size: 14px;
	}
	.spinner {
		width: 18px;
		height: 18px;
		border: 2px solid var(--line);
		border-top-color: var(--accent);
		border-radius: 50%;
		animation: spin 0.8s linear infinite;
	}
	@keyframes spin {
		to {
			transform: rotate(360deg);
		}
	}
</style>
