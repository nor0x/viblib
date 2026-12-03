<script lang="ts">
	import { boardHref, type BoardImage } from '#lib/moodboard.js';

	/** A tilted wall of moodboard images in columns that drift up and down, endlessly. */
	let { images }: { images: BoardImage[] } = $props();

	const GAP = 14;
	/** Pixels a second the columns drift. */
	const SPEED = 16;

	let width = $state(0);
	let height = $state(0);

	const ratio = (image: BoardImage) => Math.min(Math.max(image.height / image.width, 0.7), 1.5);

	// Tilted, the wall must be bigger than its frame to reach the frame's corners: the plane is
	// 160% × 180% of it (see .plane), and every column at least as tall as the plane, so its
	// second copy is always there to fill in behind the first.
	const columnWidth = $derived(width < 640 ? 120 : 180);
	const columns = $derived.by(() => {
		if (!images.length || !width) return [];
		const count = Math.ceil((width * 1.6) / (columnWidth + GAP));
		let next = 0;
		return Array.from({ length: count }, (_, c) => {
			const column: BoardImage[] = [];
			let columnHeight = 0;
			while (columnHeight < height * 1.8 && column.length < images.length) {
				const image = images[next++ % images.length];
				column.push(image);
				columnHeight += columnWidth * ratio(image) + GAP;
			}
			return { images: column, height: columnHeight, up: c % 2 === 0 };
		});
	});
</script>

<!-- Decoration: the images are links for a pointer, but the hero's text has the one real link to the board. -->
<div class="frame" bind:clientWidth={width} bind:clientHeight={height} aria-hidden="true">
	<div class="plane" style:--gap="{GAP}px" style:--column="{columnWidth}px">
		{#each columns as column, c (c)}
			<div class="column" class:up={column.up} style:--duration="{Math.round(column.height / SPEED)}s">
				<!-- Two copies: moving by exactly one copy's height loops without a seam. -->
				{#each [0, 1] as copy (copy)}
					{#each column.images as image, i (i)}
						<a href={boardHref(image)} tabindex="-1" title={image.title}>
							<img
								src={image.thumb}
								alt=""
								decoding="async"
								draggable="false"
								style:aspect-ratio="1 / {ratio(image)}"
							/>
						</a>
					{/each}
				{/each}
			</div>
		{/each}
	</div>
</div>

<style>
	.frame {
		position: absolute;
		inset: 0;
		overflow: hidden;
		perspective: 1600px;
	}
	.plane {
		position: absolute;
		left: -30%;
		top: -40%;
		width: 160%;
		height: 180%;
		display: flex;
		justify-content: center;
		/* Columns as tall as their images, so -50% is exactly one copy. */
		align-items: flex-start;
		gap: var(--gap);
		/* Flat (no preserve-3d): in a shared 3D context, clicks land on the plane instead of the image. */
		transform: rotateX(20deg) rotateY(-4deg) rotateZ(-14deg);
	}
	.column {
		flex: none;
		width: var(--column);
		display: flex;
		flex-direction: column;
		animation: drift-down var(--duration) linear infinite;
		will-change: transform;
	}
	.column.up {
		animation-name: drift-up;
	}
	/* Hold still under the pointer, so an image can be picked. */
	.column:hover {
		animation-play-state: paused;
	}
	@keyframes drift-up {
		from {
			transform: translateY(0);
		}
		to {
			transform: translateY(-50%);
		}
	}
	@keyframes drift-down {
		from {
			transform: translateY(-50%);
		}
		to {
			transform: translateY(0);
		}
	}
	a {
		display: block;
		/* A margin rather than a flex gap, so both copies are exactly the same height. */
		margin-bottom: var(--gap);
		border-radius: 12px;
		overflow: hidden;
		background: var(--paper-2);
		box-shadow: 0 10px 30px -12px rgb(30 15 5 / 0.45);
		transition: transform 0.3s ease, box-shadow 0.3s ease;
	}
	a:hover {
		transform: scale(1.05);
		box-shadow: 0 24px 50px -16px rgb(30 15 5 / 0.6);
	}
	img {
		display: block;
		width: 100%;
		object-fit: cover;
	}
	@media (prefers-reduced-motion: reduce) {
		.column {
			animation: none;
		}
	}
</style>
