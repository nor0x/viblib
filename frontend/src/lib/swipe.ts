import type { Action } from 'svelte/action';

interface SwipeHandlers {
	next: () => void;
	prev: () => void;
}

/**
 * Horizontal finger swipes on an element: left calls `next`, right calls `prev`. Listeners are
 * passive, so vertical scrolling is untouched, and the tap the browser fires after a swipe is
 * swallowed so a swipe doesn't also count as a click (e.g. opening the lightbox).
 */
export const swipe: Action<HTMLElement, SwipeHandlers> = (node, handlers) => {
	let current = handlers;
	let startX = 0;
	let startY = 0;
	let startedAt = 0;
	// When the last swipe ended. The browser may or may not follow a swipe with a click, so only a
	// click right after it is swallowed; a stale flag would eat the next real tap.
	let swipedAt = 0;

	function start(e: TouchEvent) {
		if (e.touches.length !== 1) return;
		startX = e.touches[0].clientX;
		startY = e.touches[0].clientY;
		startedAt = Date.now();
		swipedAt = 0;
	}

	function end(e: TouchEvent) {
		const touch = e.changedTouches[0];
		const dx = touch.clientX - startX;
		const dy = touch.clientY - startY;
		// A deliberate, mostly sideways flick; slow drags and diagonal scrolls don't count.
		if (Math.abs(dx) > 40 && Math.abs(dx) > 1.5 * Math.abs(dy) && Date.now() - startedAt < 800) {
			swipedAt = Date.now();
			if (dx < 0) current.next();
			else current.prev();
		}
	}

	function click(e: MouseEvent) {
		if (Date.now() - swipedAt > 500) return;
		swipedAt = 0;
		e.preventDefault();
		e.stopImmediatePropagation();
	}

	node.addEventListener('touchstart', start, { passive: true });
	node.addEventListener('touchend', end, { passive: true });
	node.addEventListener('click', click, true);

	return {
		update(next) {
			current = next;
		},
		destroy() {
			node.removeEventListener('touchstart', start);
			node.removeEventListener('touchend', end);
			node.removeEventListener('click', click, true);
		}
	};
};
