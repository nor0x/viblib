<script lang="ts">
	import { onMount } from 'svelte';
	import { goto } from '$app/navigation';
	import { page } from '$app/state';
	import { api, type Image, type PostDetail } from '#lib/api.js';
	import { COLUMN_WIDTH, InfiniteMasonry, type BoardImage, type Tile } from '#lib/moodboard.js';
	import BookCover from '#lib/components/BookCover.svelte';
	import ImageCarousel from '#lib/components/ImageCarousel.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();

	const MIN_SCALE = 0.3;
	const MAX_SCALE = 3;
	/** Thumbnails are 400px wide; past that on screen, tiles switch to the full image. */
	const THUMB_PIXELS = 400;

	let viewport = $state<HTMLDivElement>();
	let world = $state<HTMLDivElement>();
	let seed = $state(Math.floor(Math.random() * 1e9));
	// Opened from a link to one image (?post=…&image=…): that image starts the wall, selected.
	// svelte-ignore state_referenced_locally
	let focus = $state(data.focus);
	const masonry = $derived(new InfiniteMasonry(data.images, seed, focus?.image));

	// The view: screen = world * scale + translation. Kept out of $state and applied straight to
	// the DOM, so dragging doesn't re-render anything.
	let scale = 1;
	let tx = 0;
	let ty = 0;

	let tiles = $state.raw<Tile[]>([]);
	let full = $state(false);
	// World rectangle the rendered tiles cover (viewport plus a margin).
	let rendered = { left: 0, top: 0, right: 0, bottom: 0 };

	let selected = $state<{ key: string; image: BoardImage } | null>(null);
	let detail = $state<PostDetail | null>(null);
	let loadingDetail = $state(false);
	let interacted = $state(false);

	// The sheet's carousel: just the tapped image until the post loads, then all of the post's
	// images, starting on the tapped one. The frame takes the tapped image's own shape; only very
	// tall ones (over 2:1) are letterboxed.
	const sheetImages = $derived.by((): Image[] => {
		if (!selected) return [];
		const { full, width, height } = selected.image;
		return detail?.images.length ? detail.images : [{ url: full, width, height, caption: null }];
	});
	const sheetStart = $derived(Math.max(0, sheetImages.findIndex((i) => i.url === selected?.image.full)));
	const sheetRatio = $derived(
		selected ? Math.min(selected.image.height / selected.image.width, 2) : 1
	);

	function size() {
		return { w: viewport?.clientWidth ?? 1, h: viewport?.clientHeight ?? 1 };
	}

	/** World rectangle on screen right now. */
	function visibleRect() {
		const { w, h } = size();
		return { left: -tx / scale, top: -ty / scale, right: (w - tx) / scale, bottom: (h - ty) / scale };
	}

	function render(force = false) {
		if (!world) return;
		world.style.transform = `translate3d(${tx}px, ${ty}px, 0) scale(${scale})`;

		const useFull = scale * COLUMN_WIDTH * (window.devicePixelRatio || 1) > THUMB_PIXELS * 1.1;
		const v = visibleRect();
		const inside = v.left >= rendered.left && v.top >= rendered.top && v.right <= rendered.right && v.bottom <= rendered.bottom;
		if (!force && inside && useFull === full) return;

		// Render half a screen beyond each edge so panning doesn't reveal gaps.
		const mx = (v.right - v.left) / 2;
		const my = (v.bottom - v.top) / 2;
		rendered = { left: v.left - mx, top: v.top - my, right: v.right + mx, bottom: v.bottom + my };
		full = useFull;
		tiles = masonry.tilesIn(rendered.left, rendered.top, rendered.right, rendered.bottom);
	}

	let frame = 0;
	function schedule() {
		if (!frame) frame = requestAnimationFrame(() => ((frame = 0), render()));
	}

	function zoomAt(px: number, py: number, factor: number) {
		const next = Math.min(MAX_SCALE, Math.max(MIN_SCALE, scale * factor));
		tx = px - (px - tx) * (next / scale);
		ty = py - (py - ty) * (next / scale);
		scale = next;
		schedule();
	}

	/** Smooth zoom for the buttons and keys, around the centre of the screen. */
	function animateZoom(factor: number) {
		const { w, h } = size();
		const from = scale;
		const to = Math.min(MAX_SCALE, Math.max(MIN_SCALE, scale * factor));
		const start = performance.now();
		const step = (now: number) => {
			const t = Math.min(1, (now - start) / 220);
			const eased = 1 - (1 - t) ** 3;
			zoomAt(w / 2, h / 2, (from + (to - from) * eased) / scale);
			if (t < 1) requestAnimationFrame(step);
		};
		requestAnimationFrame(step);
	}

	function reset() {
		const { w, h } = size();
		scale = w < 600 ? 0.6 : 1;
		// Start looking at the middle of the wall.
		tx = w / 2 - (COLUMN_WIDTH / 2) * scale;
		ty = h / 2 - 300 * scale;
		render(true);
	}

	function shuffle() {
		focus = null;
		seed = Math.floor(Math.random() * 1e9);
		rendered = { left: 0, top: 0, right: 0, bottom: 0 };
		queueMicrotask(() => render(true));
	}

	// --- Pointer input: one finger/mouse pans (with momentum), two fingers pinch. ---
	const pointers = new Map<number, { x: number; y: number }>();
	let moved = 0;
	let velocity = { x: 0, y: 0 };
	let lastMove = 0;
	let pinch: { dist: number; midX: number; midY: number } | null = null;
	let glide = 0;

	function local(e: PointerEvent | WheelEvent) {
		const r = viewport!.getBoundingClientRect();
		return { x: e.clientX - r.left, y: e.clientY - r.top };
	}

	function onPointerDown(e: PointerEvent) {
		if (e.button !== 0) return;
		cancelAnimationFrame(glide);
		viewport!.setPointerCapture(e.pointerId);
		pointers.set(e.pointerId, local(e));
		moved = 0;
		velocity = { x: 0, y: 0 };
		lastMove = performance.now();
		if (pointers.size === 2) {
			const [a, b] = [...pointers.values()];
			pinch = { dist: Math.hypot(a.x - b.x, a.y - b.y), midX: (a.x + b.x) / 2, midY: (a.y + b.y) / 2 };
		}
	}

	function onPointerMove(e: PointerEvent) {
		const prev = pointers.get(e.pointerId);
		if (!prev) return;
		const p = local(e);
		pointers.set(e.pointerId, p);

		if (pointers.size === 2 && pinch) {
			const [a, b] = [...pointers.values()];
			const dist = Math.hypot(a.x - b.x, a.y - b.y);
			const midX = (a.x + b.x) / 2;
			const midY = (a.y + b.y) / 2;
			tx += midX - pinch.midX;
			ty += midY - pinch.midY;
			zoomAt(midX, midY, dist / pinch.dist);
			pinch = { dist, midX, midY };
			moved += 10;
		} else if (pointers.size === 1) {
			const dx = p.x - prev.x;
			const dy = p.y - prev.y;
			tx += dx;
			ty += dy;
			moved += Math.abs(dx) + Math.abs(dy);
			const now = performance.now();
			const dt = Math.max(1, now - lastMove);
			// Smoothed px/ms, for the glide after release.
			velocity = { x: 0.8 * (dx / dt) + 0.2 * velocity.x, y: 0.8 * (dy / dt) + 0.2 * velocity.y };
			lastMove = now;
			schedule();
		}
		if (moved > 6) interacted = true;
	}

	function onPointerUp(e: PointerEvent) {
		if (!pointers.has(e.pointerId)) return;
		const wasSingle = pointers.size === 1;
		pointers.delete(e.pointerId);
		if (pointers.size < 2) pinch = null;
		if (!wasSingle) return;

		// A tap, not a drag: open the image under the pointer.
		if (moved <= 6) {
			const el = document.elementFromPoint(e.clientX, e.clientY)?.closest<HTMLElement>('[data-key]');
			const tile = el && tiles.find((t) => t.key === el.dataset.key);
			if (tile) open(tile);
			return;
		}
		// Keep gliding with the release velocity unless the pointer stopped first.
		if (performance.now() - lastMove < 80 && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
			let { x: vx, y: vy } = velocity;
			let last = performance.now();
			const step = (now: number) => {
				const dt = now - last;
				last = now;
				tx += vx * dt;
				ty += vy * dt;
				const decay = Math.pow(0.995, dt);
				vx *= decay;
				vy *= decay;
				render();
				if (Math.hypot(vx, vy) > 0.02) glide = requestAnimationFrame(step);
			};
			glide = requestAnimationFrame(step);
		}
	}

	function onWheel(e: WheelEvent) {
		e.preventDefault();
		cancelAnimationFrame(glide);
		interacted = true;
		const unit = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? size().h : 1;
		if (e.ctrlKey || e.metaKey) {
			// Trackpad pinch arrives as ctrl+wheel.
			const p = local(e);
			zoomAt(p.x, p.y, Math.exp((-e.deltaY * unit) / 300));
		} else {
			tx -= e.deltaX * unit;
			ty -= e.deltaY * unit;
			schedule();
		}
	}

	function onKeydown(e: KeyboardEvent) {
		if (e.key === 'Escape' && selected) return close();
		if (e.target instanceof HTMLElement && e.target.closest('.panel')) return;
		const step = 120;
		const keys: Record<string, () => void> = {
			ArrowLeft: () => (tx += step),
			ArrowRight: () => (tx -= step),
			ArrowUp: () => (ty += step),
			ArrowDown: () => (ty -= step),
			'+': () => animateZoom(1.4),
			'=': () => animateZoom(1.4),
			'-': () => animateZoom(1 / 1.4),
			'0': reset
		};
		if (!keys[e.key]) return;
		e.preventDefault();
		interacted = true;
		keys[e.key]();
		schedule();
	}

	/** Shows the tile's sheet; `post` when its post is already loaded. */
	async function open(tile: Tile, post?: PostDetail) {
		selected = { key: tile.key, image: tile.image };
		interacted = true;
		detail = post ?? null;
		if (post) return;
		loadingDetail = true;
		try {
			const post = await api.post(fetch, tile.image.postId);
			if (selected?.key === tile.key) detail = post;
		} finally {
			if (selected?.key === tile.key) loadingDetail = false;
		}
	}

	function close() {
		selected = null;
		detail = null;
		viewport?.focus();
		// Drop ?post=…&image=…, so a reload starts a fresh wall rather than reopening the image.
		if (page.url.search) goto('/moodboard', { shallow: true, replace: true });
	}

	/** Centres the view on the image the board was opened for, and selects it. */
	function showFocus() {
		if (!focus) return;
		const tile = masonry.firstTile();
		const { w, h } = size();
		tx = w / 2 - (tile.x + tile.w / 2) * scale;
		ty = h / 2 - (tile.y + tile.h / 2) * scale;
		render(true);
		open(tile, focus.detail);
	}

	onMount(() => {
		reset();
		showFocus();
		const el = viewport!;
		// Non-passive so the page itself never scrolls or zooms under the board.
		el.addEventListener('wheel', onWheel, { passive: false });
		const resize = new ResizeObserver(() => render(true));
		resize.observe(el);
		return () => {
			el.removeEventListener('wheel', onWheel);
			resize.disconnect();
			cancelAnimationFrame(glide);
			cancelAnimationFrame(frame);
		};
	});
</script>

<svelte:head><title>Moodboard · Vibe Shelf</title></svelte:head>
<svelte:window onkeydown={onKeydown} />

<div class="board">
	<!-- The board takes its own keys (arrows pan, +/- zoom), so it must be focusable; "application"
	     is the ARIA role for exactly that, which the lint doesn't count as interactive. -->
	<!-- svelte-ignore a11y_no_noninteractive_tabindex -->
	<div
		class="viewport"
		bind:this={viewport}
		role="application"
		aria-label="Moodboard. Drag to explore, pinch or Ctrl+scroll to zoom, select an image to see its books."
		tabindex="0"
		onpointerdown={onPointerDown}
		onpointermove={onPointerMove}
		onpointerup={onPointerUp}
		onpointercancel={onPointerUp}
	>
		<div class="world" bind:this={world}>
			{#each tiles as tile (tile.key)}
				<button
					class="tile"
					class:selected={selected?.key === tile.key}
					data-key={tile.key}
					style:transform="translate({tile.x}px, {tile.y}px)"
					style:width="{tile.w}px"
					style:height="{tile.h}px"
					tabindex="-1"
					aria-label={tile.image.title}
				>
					<img
						src={full ? tile.image.full : tile.image.thumb}
						alt=""
						loading="lazy"
						decoding="async"
						draggable="false"
						onload={(e) => e.currentTarget.classList.add('loaded')}
					/>
				</button>
			{/each}
		</div>
	</div>

	{#if data.images.length === 0}
		<div class="empty-board">No images on the shelf yet.</div>
	{/if}

	{#if !interacted && data.images.length}
		<div class="hint">
			<span class="wide">Drag to explore · pinch or Ctrl+scroll to zoom · tap an image for its books</span>
			<span class="narrow">Drag to explore · pinch to zoom · tap for books</span>
		</div>
	{/if}

	<div class="controls">
		<button onclick={() => animateZoom(1.4)} aria-label="Zoom in">+</button>
		<button onclick={() => animateZoom(1 / 1.4)} aria-label="Zoom out">−</button>
		<button onclick={reset} aria-label="Back to the start">⌖</button>
		<button onclick={shuffle} aria-label="Shuffle the images">⤮</button>
	</div>

	{#if selected}
		<aside class="panel" aria-label="Books for this image">
			<button class="close" onclick={close} aria-label="Close">×</button>
			<div class="preview">
				<!-- Remounts once the post loads, opening on the image that was tapped. -->
				{#key `${selected.key}:${detail ? 'all' : 'one'}`}
					<ImageCarousel
						images={sheetImages}
						href="/vibes/{selected.image.postId}"
						label={selected.image.title}
						ratio={sheetRatio}
						start={sheetStart}
						autoplay={false}
						fit="contain"
					/>
				{/key}
			</div>
			<h2>{selected.image.title}</h2>
			<a class="open" href="/vibes/{selected.image.postId}">Open this vibe →</a>

			{#if loadingDetail}
				<p class="muted">Finding its books…</p>
			{:else if detail}
				{#if detail.books.length === 0}
					<p class="muted">No books found for this vibe yet.</p>
				{:else}
					<h3>{detail.books.length} book{detail.books.length === 1 ? '' : 's'} that feel like this</h3>
					<ol class="books">
						{#each detail.books.slice(0, 10) as entry (entry.book.id)}
							<li>
								<a href="/books/{entry.book.id}">
									<BookCover title={entry.book.title} author={entry.book.author} coverUrl={entry.book.coverUrl} width={48} />
									<span>
										<strong>{entry.book.title}</strong>
										<span class="muted">{entry.book.author ?? 'Unknown author'}</span>
										<span class="muted small">{entry.mentions} reader{entry.mentions === 1 ? '' : 's'}</span>
									</span>
								</a>
							</li>
						{/each}
					</ol>
					{#if detail.books.length > 10}
						<a class="open" href="/vibes/{selected.image.postId}">All {detail.books.length} books →</a>
					{/if}
				{/if}
			{/if}
		</aside>
	{/if}
</div>

<style>
	.board {
		position: relative;
		height: calc(100svh - 61px);
		overflow: hidden;
		background: var(--paper-2);
	}
	.viewport {
		position: absolute;
		inset: 0;
		overflow: hidden;
		/* All gestures are ours: no browser scrolling or pinch-zoom on the board. */
		touch-action: none;
		cursor: grab;
		user-select: none;
		-webkit-user-select: none;
		outline: none;
	}
	.viewport:active {
		cursor: grabbing;
	}
	.world {
		position: absolute;
		left: 0;
		top: 0;
		transform-origin: 0 0;
		will-change: transform;
	}
	.tile {
		position: absolute;
		left: 0;
		top: 0;
		padding: 0;
		border: 0;
		border-radius: 10px;
		overflow: hidden;
		background: color-mix(in srgb, var(--ink) 8%, transparent);
		cursor: pointer;
		transition: box-shadow 0.2s;
	}
	.tile img {
		width: 100%;
		height: 100%;
		object-fit: cover;
		display: block;
		opacity: 0;
		transition: opacity 0.35s ease;
		pointer-events: none;
	}
	.tile img:global(.loaded) {
		opacity: 1;
	}
	.tile.selected {
		box-shadow:
			0 0 0 4px var(--paper),
			0 0 0 8px var(--accent);
	}
	.hint,
	.empty-board {
		position: absolute;
		left: 50%;
		bottom: max(20px, env(safe-area-inset-bottom));
		translate: -50% 0;
		padding: 8px 16px;
		border-radius: 999px;
		background: rgb(20 15 10 / 0.75);
		color: #fff;
		font-size: 13px;
		white-space: nowrap;
		pointer-events: none;
		max-width: calc(100% - 32px);
		overflow: hidden;
		text-overflow: ellipsis;
	}
	.empty-board {
		bottom: 50%;
	}
	.hint .narrow {
		display: none;
	}
	/* Phones: shorter, and left of the zoom buttons instead of under them. */
	@media (max-width: 640px) {
		.hint {
			left: 16px;
			translate: none;
			max-width: calc(100% - 90px);
			white-space: normal;
		}
		.hint .wide {
			display: none;
		}
		.hint .narrow {
			display: inline;
		}
	}
	.controls {
		position: absolute;
		right: 16px;
		bottom: max(16px, env(safe-area-inset-bottom));
		display: grid;
		gap: 6px;
	}
	.controls button {
		width: 42px;
		height: 42px;
		border-radius: 50%;
		border: 1px solid var(--line);
		background: var(--card);
		color: var(--ink);
		font-size: 20px;
		line-height: 1;
		cursor: pointer;
		box-shadow: var(--shadow);
	}
	.panel {
		position: absolute;
		top: 12px;
		right: 12px;
		bottom: 12px;
		width: min(380px, calc(100% - 24px));
		overflow-y: auto;
		overscroll-behavior: contain;
		padding: 16px;
		border-radius: var(--radius);
		background: var(--card);
		box-shadow: 0 10px 40px rgb(0 0 0 / 0.3);
		animation: slide-in 0.22s ease-out;
	}
	@keyframes slide-in {
		from {
			opacity: 0;
			translate: 24px 0;
		}
	}
	/* Stays in view while the panel scrolls, laid over the image's corner (the negative bottom margin
	   takes it out of the flow) so the image can use the panel's full width. */
	.close {
		position: sticky;
		top: 0;
		display: block;
		width: 36px;
		height: 36px;
		margin: -4px -4px -32px auto;
		border-radius: 50%;
		border: 0;
		background: var(--paper-2);
		color: var(--ink);
		font-size: 22px;
		cursor: pointer;
		z-index: 1;
	}
	/* The frame has the tapped image's shape; capped in height, images still show whole (contain). */
	.preview {
		border-radius: 10px;
		overflow: hidden;
	}
	.preview :global(.carousel) {
		max-height: 420px;
	}
	/* The close button covers the top right corner, so the image counter goes left. */
	.preview :global(.count) {
		right: auto;
		left: 10px;
	}
	h2 {
		font-size: 20px;
		margin: 12px 0 4px;
	}
	h3 {
		font-size: 16px;
		margin: 18px 0 8px;
	}
	.open {
		font-size: 14px;
		color: var(--accent);
		font-weight: 500;
	}
	.books {
		list-style: none;
		margin: 0 0 12px;
		padding: 0;
		display: grid;
		gap: 10px;
	}
	.books a {
		display: flex;
		gap: 12px;
		align-items: center;
		text-decoration: none;
	}
	.books a > span {
		display: grid;
		min-width: 0;
		font-size: 13px;
	}
	.books strong {
		font-family: var(--serif);
		font-size: 15px;
	}
	.small {
		font-size: 12px;
	}
	/* Phones: the books come up as a bottom sheet. */
	@media (max-width: 640px) {
		.panel {
			top: auto;
			left: 0;
			right: 0;
			bottom: 0;
			width: auto;
			max-height: 70svh;
			border-radius: var(--radius) var(--radius) 0 0;
			padding-bottom: max(16px, env(safe-area-inset-bottom));
			animation-name: sheet-up;
		}
		@keyframes sheet-up {
			from {
				translate: 0 40px;
				opacity: 0;
			}
		}
		/* Edge to edge across the sheet at the image's own aspect ratio; the sheet scrolls for the books. */
		.preview {
			margin: -16px -16px 0;
			border-radius: 0;
		}
		.preview :global(.carousel) {
			max-height: none;
		}
	}
</style>
