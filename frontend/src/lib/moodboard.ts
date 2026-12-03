/** One image the board can show (from /api/moodboard). */
export interface BoardImage {
	postId: string;
	title: string;
	thumb: string;
	full: string;
	width: number;
	height: number;
}

/** An image placed on the board, in world coordinates. */
export interface Tile {
	key: string;
	x: number;
	y: number;
	w: number;
	h: number;
	image: BoardImage;
}

/** An image's file name, which is how links name it: /moodboard?post=…&image=… opens the board on it. */
export const imageFile = (url: string) => url.slice(url.lastIndexOf('/') + 1);

/** Link to the moodboard, opened on this image. */
export const boardHref = (image: BoardImage) =>
	`/moodboard?post=${encodeURIComponent(image.postId)}&image=${encodeURIComponent(imageFile(image.full))}`;

export const COLUMN_WIDTH = 240;
export const GAP = 8;
const PITCH = COLUMN_WIDTH + GAP;

/** Deterministic 32-bit hash of two integers and a seed (murmur3-style finalizer). */
function hash(a: number, b: number, seed: number): number {
	let h = (Math.imul(a | 0, 0x27d4eb2d) ^ Math.imul(b | 0, 0x165667b1) ^ seed) >>> 0;
	h = Math.imul(h ^ (h >>> 15), 0x85ebca6b);
	h = Math.imul(h ^ (h >>> 13), 0xc2b2ae35);
	return (h ^ (h >>> 16)) >>> 0;
}

interface Column {
	/** Tiles at and below the column's start, top to bottom. */
	down: Tile[];
	/** Tiles above the start, bottom to top. */
	up: Tile[];
	downEnd: number;
	upStart: number;
}

/**
 * An endless masonry wall: columns extend forever in every direction and are filled on demand.
 *
 * Images come from a seeded shuffle of the pool, laid on a lattice: column c, position k shows
 * image (c·stride + k) mod N. Within a column nothing repeats for N tiles, and the stride is picked
 * so neighbouring columns are as far apart in the sequence as possible, so the same image never
 * turns up next to itself. Picking each tile by an independent hash instead makes repeats among a
 * screenful of tiles a near certainty (the birthday problem). Everything is a pure function of
 * (column, position, seed), so panning back always finds the same images.
 */
export class InfiniteMasonry {
	private columns = new Map<number, Column>();
	private order: BoardImage[];
	private stride: number;
	private seed: number;

	/** `first`, if given, is the tile at column 0, position 0 (see {@link firstTile}). */
	constructor(images: BoardImage[], seed = 1, first?: BoardImage) {
		this.seed = seed;
		this.order = first ? [first, ...shuffled(images.filter((i) => i.full !== first.full), seed)] : shuffled(images, seed);
		this.stride = bestStride(this.order.length);
	}

	/** The tile at column 0, position 0: the first image of the order. */
	firstTile(): Tile {
		const col = this.column(0);
		this.extendDown(col, 0, col.downEnd + 1);
		return col.down[0];
	}

	/** All tiles that overlap the given world rectangle. */
	tilesIn(left: number, top: number, right: number, bottom: number): Tile[] {
		if (this.order.length === 0) return [];
		const tiles: Tile[] = [];
		for (let c = Math.floor(left / PITCH); c <= Math.floor(right / PITCH); c++) {
			const col = this.column(c);
			this.extendDown(col, c, bottom);
			this.extendUp(col, c, top);
			for (const t of col.down) if (t.y < bottom && t.y + t.h > top) tiles.push(t);
			for (const t of col.up) if (t.y < bottom && t.y + t.h > top) tiles.push(t);
		}
		return tiles;
	}

	private column(c: number): Column {
		let col = this.columns.get(c);
		if (!col) {
			// Stagger columns so rows never line up into a plain grid.
			const start = (hash(c, 0x9e3779b9, this.seed) % 320) - 160;
			col = { down: [], up: [], downEnd: start, upStart: start };
			this.columns.set(c, col);
		}
		return col;
	}

	private tile(c: number, k: number, y: number): Tile {
		const n = this.order.length;
		const image = this.order[(((c * this.stride + k) % n) + n) % n];
		const ratio = Math.min(Math.max(image.height / image.width, 0.6), 1.7);
		const h = Math.round(COLUMN_WIDTH * ratio);
		return { key: `${c}:${k}`, x: c * PITCH, y, w: COLUMN_WIDTH, h, image };
	}

	private extendDown(col: Column, c: number, until: number) {
		while (col.downEnd < until) {
			const t = this.tile(c, col.down.length, col.downEnd);
			col.down.push(t);
			col.downEnd += t.h + GAP;
		}
	}

	private extendUp(col: Column, c: number, until: number) {
		while (col.upStart > until) {
			const t = this.tile(c, -(col.up.length + 1), 0);
			t.y = col.upStart - GAP - t.h;
			col.up.push(t);
			col.upStart = t.y;
		}
	}
}

/** Fisher–Yates with a seeded generator, so a seed always gives the same wall. */
function shuffled<T>(items: T[], seed: number): T[] {
	const out = [...items];
	for (let i = out.length - 1; i > 0; i--) {
		const j = hash(i, 0x51ed270b, seed) % (i + 1);
		[out[i], out[j]] = [out[j], out[i]];
	}
	return out;
}

/**
 * The column offset that keeps repeats farthest apart: maximises, over the nearest `columns`
 * neighbours d, the smallest circular distance between d·stride and 0 (mod n). That distance is
 * how many rows a column must be scrolled before it shows an image a nearby column shows.
 */
export function bestStride(n: number, columns = 40): number {
	if (n <= 2) return 1;
	let best = 1;
	let bestGap = -1;
	for (let stride = 1; stride < n; stride++) {
		let gap = Infinity;
		for (let d = 1; d <= columns && gap > bestGap; d++) {
			const r = (d * stride) % n;
			gap = Math.min(gap, r, n - r);
		}
		if (gap > bestGap) {
			bestGap = gap;
			best = stride;
		}
	}
	return best;
}
