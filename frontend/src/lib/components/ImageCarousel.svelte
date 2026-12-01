<script lang="ts">
	import { onMount } from 'svelte';
	import type { Image } from '#lib/api.js';

	interface Props {
		images: Image[];
		/** Link for every slide; slide n > 0 opens the post on that image. */
		href: string;
		label: string;
		/** Height / width of the frame, taken from the first image. */
		ratio: number;
		/** Images the post has in total (may be more than are passed in). */
		total?: number;
		/** Slide to open on. */
		start?: number;
		/** Advance on its own while on screen. */
		autoplay?: boolean;
		/** "contain" shows every image whole (letterboxed) instead of filling the frame. */
		fit?: 'cover' | 'contain';
	}

	let { images, href, label, ratio, total = images.length, start = 0, autoplay = true, fit = 'cover' }: Props = $props();

	// svelte-ignore state_referenced_locally
	const first = Math.max(0, Math.min(images.length - 1, start));
	let track = $state<HTMLDivElement>();
	let index = $state(first);
	// Slides in this range have had their image requested: the current one, plus its neighbours once
	// the card is on screen.
	let revealedFrom = $state(first);
	let revealedTo = $state(first);
	let visible = $state(false);
	let paused = $state(false);
	// Once someone swipes or clicks the arrows, this card stops advancing on its own.
	let userControlled = $state(false);
	let reducedMotion = $state(false);

	const many = $derived(images.length > 1);

	function reveal(i: number) {
		if (i > revealedTo) revealedTo = Math.min(i, images.length - 1);
		if (i < revealedFrom) revealedFrom = Math.max(i, 0);
	}

	function go(i: number, smooth = true) {
		if (!track) return;
		reveal(i + 1);
		track.scrollTo({ left: i * track.clientWidth, behavior: smooth && !reducedMotion ? 'smooth' : 'instant' });
	}

	/** Back to the first image with a quick fade instead of rewinding through every slide. */
	async function wrapToStart() {
		if (!track) return;
		if (reducedMotion) return go(0, false);
		await track.animate([{ opacity: 1 }, { opacity: 0.15 }], { duration: 220, easing: 'ease-in' }).finished;
		go(0, false);
		track.animate([{ opacity: 0.15 }, { opacity: 1 }], { duration: 320, easing: 'ease-out' });
	}

	function step(delta: number) {
		userControlled = true;
		go(Math.max(0, Math.min(images.length - 1, index + delta)));
	}

	function onScroll() {
		if (!track) return;
		const position = track.scrollLeft / track.clientWidth;
		index = Math.max(0, Math.min(images.length - 1, Math.round(position)));
		// While a swipe is in progress the next slide is already partly visible.
		reveal(Math.ceil(position) + 1);
		reveal(Math.floor(position) - 1);
	}

	function onWheel(e: WheelEvent) {
		if (Math.abs(e.deltaX) > Math.abs(e.deltaY)) userControlled = true;
	}

	function onKeydown(e: KeyboardEvent) {
		if (e.key === 'ArrowRight') step(1);
		else if (e.key === 'ArrowLeft') step(-1);
		else return;
		e.preventDefault();
	}

	onMount(() => {
		reducedMotion = matchMedia('(prefers-reduced-motion: reduce)').matches;
		if (!track) return;
		if (first > 0) track.scrollLeft = first * track.clientWidth;
		// Only cards that are mostly on screen advance.
		const observer = new IntersectionObserver(
			([entry]) => {
				visible = entry.intersectionRatio >= 0.6;
				if (entry.isIntersecting) {
					reveal(index + 1);
					reveal(index - 1);
				}
			},
			{ threshold: [0, 0.6, 1] }
		);
		observer.observe(track);
		// Passive, so these never delay the swipe itself.
		const el = track;
		const touched = () => (userControlled = true);
		el.addEventListener('touchstart', touched, { passive: true });
		el.addEventListener('wheel', onWheel, { passive: true });
		return () => {
			observer.disconnect();
			el.removeEventListener('touchstart', touched);
			el.removeEventListener('wheel', onWheel);
		};
	});

	$effect(() => {
		if (!autoplay || !many || !visible || paused || userControlled || reducedMotion) return;
		// Each card gets its own rhythm so the grid doesn't change in lockstep.
		const timer = setInterval(
			() => {
				if (document.hidden) return;
				if (index + 1 < images.length) go(index + 1);
				else wrapToStart();
			},
			3800 + Math.random() * 2400
		);
		return () => clearInterval(timer);
	});
</script>

<div
	class="carousel"
	class:contain={fit === 'contain'}
	style:aspect-ratio="1 / {ratio}"
	role="region"
	aria-roledescription="carousel"
	aria-label={label}
	onpointerenter={(e) => e.pointerType === 'mouse' && (paused = true)}
	onpointerleave={(e) => e.pointerType === 'mouse' && (paused = false)}
	onfocusin={() => (paused = true)}
	onfocusout={() => (paused = false)}
>
	<div class="track" bind:this={track} onscroll={onScroll}>
		{#each images as image, i (image.url)}
			<a
				class="slide"
				href={i === 0 ? href : `${href}?image=${i}`}
				tabindex={i === index ? 0 : -1}
				onkeydown={onKeydown}
				aria-label={many ? `${label}, image ${i + 1} of ${total}` : label}
			>
				{#if i >= revealedFrom && i <= revealedTo}
					<img src={image.url} alt="" loading={i === first ? 'lazy' : 'eager'} draggable="false" />
				{/if}
			</a>
		{/each}
	</div>

	{#if many}
		<!-- "+" when the post has more images than the card carries (see them on the post page). -->
		<span class="count" aria-hidden="true">{index + 1}/{images.length}{total > images.length ? '+' : ''}</span>
		<button class="arrow prev" onclick={() => step(-1)} disabled={index === 0} aria-label="Previous image">‹</button>
		<button class="arrow next" onclick={() => step(1)} disabled={index === images.length - 1} aria-label="Next image">›</button>
		<div class="dots">
			{#each images as image, i (image.url)}
				<button
					class:on={i === index}
					onclick={() => {
						userControlled = true;
						go(i);
					}}
					aria-label="Show image {i + 1}"
					aria-current={i === index}
				></button>
			{/each}
		</div>
	{/if}
</div>

<style>
	.carousel {
		position: relative;
		background: var(--paper-2);
	}
	.track {
		display: flex;
		height: 100%;
		overflow-x: auto;
		scroll-snap-type: x mandatory;
		/* Keep trackpad swipes from turning into browser back/forward. */
		overscroll-behavior-x: contain;
		scrollbar-width: none;
	}
	.track::-webkit-scrollbar {
		display: none;
	}
	.slide {
		flex: 0 0 100%;
		scroll-snap-align: start;
		/* One image per swipe, even on a fast fling. */
		scroll-snap-stop: always;
		background: var(--paper-2);
	}
	img {
		width: 100%;
		height: 100%;
		object-fit: cover;
		display: block;
		user-select: none;
	}
	.contain img {
		object-fit: contain;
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
		font-variant-numeric: tabular-nums;
		pointer-events: none;
	}
	.dots {
		position: absolute;
		left: 0;
		right: 0;
		bottom: 8px;
		display: flex;
		justify-content: center;
		gap: 2px;
	}
	.dots button {
		width: 16px;
		height: 16px;
		padding: 0;
		border: 0;
		background: none;
		cursor: pointer;
		display: grid;
		place-items: center;
	}
	.dots button::after {
		content: '';
		width: 6px;
		height: 6px;
		border-radius: 50%;
		background: rgb(255 255 255 / 0.55);
		box-shadow: 0 0 3px rgb(0 0 0 / 0.5);
		transition:
			background 0.2s,
			transform 0.2s;
	}
	.dots button.on::after {
		background: #fff;
		transform: scale(1.3);
	}
	.arrow {
		position: absolute;
		top: 50%;
		translate: 0 -50%;
		width: 32px;
		height: 32px;
		border-radius: 50%;
		border: 0;
		background: rgb(255 255 255 / 0.85);
		color: #222;
		font-size: 22px;
		line-height: 1;
		cursor: pointer;
		opacity: 0;
		transition: opacity 0.2s;
		box-shadow: 0 1px 4px rgb(0 0 0 / 0.3);
	}
	.prev {
		left: 8px;
	}
	.next {
		right: 8px;
	}
	.arrow:disabled {
		visibility: hidden;
	}
	/* Arrows only where there's a mouse; touch screens swipe. */
	@media (hover: hover) {
		.carousel:hover .arrow,
		.arrow:focus-visible {
			opacity: 1;
		}
	}
</style>
