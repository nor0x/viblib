<script lang="ts">
	interface Props {
		title: string;
		author?: string | null;
		coverUrl?: string | null;
		width?: number;
	}

	let { title, author = null, coverUrl = null, width = 96 }: Props = $props();
	let failed = $state(false);

	// Stable, muted colour per title for books without a cover image.
	const hue = $derived([...title].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7));
</script>

<div class="cover" style:width="{width}px" style:--hue={hue} title={author ? `${title} — ${author}` : title}>
	{#if coverUrl && !failed}
		<img src={coverUrl} alt="Cover of {title}" loading="lazy" onerror={() => (failed = true)} />
	{:else}
		<div class="fallback" style:font-size="{Math.max(9, width / 9)}px">
			<span class="t">{title}</span>
			{#if author && width >= 70}<span class="a">{author}</span>{/if}
		</div>
	{/if}
</div>

<style>
	.cover {
		/* Shrinks with its column on narrow screens instead of overflowing it. */
		max-width: 100%;
		aspect-ratio: 2 / 3;
		border-radius: 3px 6px 6px 3px;
		overflow: hidden;
		flex: none;
		box-shadow:
			inset 3px 0 0 rgb(0 0 0 / 0.12),
			0 2px 6px rgb(40 25 10 / 0.25);
		background: var(--paper-2);
	}
	img {
		width: 100%;
		height: 100%;
		object-fit: cover;
		display: block;
	}
	.fallback {
		height: 100%;
		display: flex;
		flex-direction: column;
		justify-content: space-between;
		padding: 10% 10% 12%;
		background: linear-gradient(160deg, hsl(var(--hue) 35% 42%), hsl(calc(var(--hue) + 30) 40% 26%));
		color: hsl(var(--hue) 40% 94%);
		font-family: var(--serif);
		line-height: 1.15;
	}
	.t {
		font-weight: 600;
		overflow: hidden;
		display: -webkit-box;
		-webkit-line-clamp: 5;
		line-clamp: 5;
		-webkit-box-orient: vertical;
	}
	.a {
		opacity: 0.8;
		font-size: 0.8em;
	}
</style>
