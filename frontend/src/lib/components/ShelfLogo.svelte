<script lang="ts">
	import light from '#lib/assets/logo_light.png';
	import lightHover from '#lib/assets/logo_light_hover.png';
	import dark from '#lib/assets/logo_dark.png';
	import darkHover from '#lib/assets/logo_dark_hover.png';
	import lightLg from '#lib/assets/logo_light_lg.png';
	import lightHoverLg from '#lib/assets/logo_light_hover_lg.png';
	import darkLg from '#lib/assets/logo_dark_lg.png';
	import darkHoverLg from '#lib/assets/logo_dark_hover_lg.png';

	/**
	 * The VibLib bookshelf: plain at rest, colored on hover, keyboard focus of an enclosing link,
	 * or touch. Size it with --shelf-w on a parent. `large` swaps in the 856px artwork for big uses.
	 */
	let { large = false }: { large?: boolean } = $props();

	const src = $derived(
		large
			? { light: lightLg, lightHover: lightHoverLg, dark: darkLg, darkHover: darkHoverLg }
			: { light, lightHover, dark, darkHover }
	);
	const w = $derived(large ? 856 : 343);
	const h = $derived(large ? 300 : 120);

	// Touch has no hover: light up while a finger is down, and a beat after, so the colored
	// shelf shows before a tap navigates away.
	let lit = $state(false);
	let timer: ReturnType<typeof setTimeout> | undefined;
	function press(e: PointerEvent) {
		if (e.pointerType === 'mouse') return;
		clearTimeout(timer);
		lit = true;
	}
	function release(e: PointerEvent) {
		if (e.pointerType === 'mouse') return;
		clearTimeout(timer);
		timer = setTimeout(() => (lit = false), 700);
	}
</script>

<!-- Both themes' plain and colored shelves, stacked. Lazy, so the hidden theme's pair isn't fetched. -->
<span
	class="shelf"
	class:lit
	aria-hidden="true"
	onpointerdown={press}
	onpointerup={release}
	onpointercancel={release}
>
	<img class="light base" src={src.light} alt="" width={w} height={h} loading="lazy" />
	<img class="light over" src={src.lightHover} alt="" width={w} height={h} loading="lazy" />
	<img class="dark base" src={src.dark} alt="" width={w} height={h} loading="lazy" />
	<img class="dark over" src={src.darkHover} alt="" width={w} height={h} loading="lazy" />
</span>

<style>
	.shelf {
		display: grid;
		width: var(--shelf-w, 114px);
		transition: transform 0.3s ease;
	}
	img {
		grid-area: 1 / 1;
		width: 100%;
		height: auto;
		transition: opacity 0.3s ease;
	}
	/* app.html sets data-theme before first paint. */
	:global(:root[data-theme='dark']) .light,
	:global(:root:not([data-theme='dark'])) .dark {
		display: none;
	}
	.over {
		opacity: 0;
	}
	/* Real pointers only, so a tap doesn't leave the hover stuck on. */
	@media (hover: hover) {
		.shelf:hover .base {
			opacity: 0;
		}
		.shelf:hover .over {
			opacity: 1;
		}
		.shelf:hover {
			transform: translateY(-1px);
		}
	}
	:global(a:focus-visible) .shelf .base,
	.shelf.lit .base {
		opacity: 0;
	}
	:global(a:focus-visible) .shelf .over,
	.shelf.lit .over {
		opacity: 1;
	}
	:global(a:focus-visible) .shelf,
	.shelf.lit {
		transform: translateY(-1px);
	}
	@media (prefers-reduced-motion: reduce) {
		.shelf,
		img {
			transition: none;
		}
		.shelf {
			transform: none !important;
		}
	}
</style>
