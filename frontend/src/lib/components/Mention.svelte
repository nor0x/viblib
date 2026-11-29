<script lang="ts">
	import { excerpt, type Mention } from '#lib/api.js';

	let { mention, href }: { mention: Mention; href: string | null } = $props();
	const parts = $derived(excerpt(mention.body, mention.mentionText));
</script>

<blockquote>
	<p>{parts.before}<mark>{parts.match}</mark>{parts.after}</p>
	<footer>
		<span>u/{mention.author ?? '[deleted]'}</span>
		<span>▲ {mention.score}</span>
		{#if href}<a {href} target="_blank" rel="noreferrer">view on Reddit ↗</a>{/if}
	</footer>
</blockquote>

<style>
	blockquote {
		margin: 0;
		padding: 8px 12px;
		border-left: 3px solid var(--line);
		font-size: 13.5px;
		color: var(--ink-2);
	}
	p {
		margin: 0 0 4px;
		overflow-wrap: anywhere;
	}
	mark {
		background: var(--accent-soft);
		color: var(--ink);
		border-radius: 3px;
		padding: 0 2px;
	}
	footer {
		display: flex;
		flex-wrap: wrap;
		column-gap: 12px;
		font-size: 12px;
		color: var(--ink-3);
	}
	a {
		color: var(--ink-3);
	}
</style>
