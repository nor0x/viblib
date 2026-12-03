import type { PagedResult } from './api.js';

type Fetch = typeof fetch;
type FetchPage<T> = (fetch: Fetch, page: number) => Promise<PagedResult<T>>;

/** A list that grows a page at a time as the reader scrolls (see InfiniteScroll). */
export class PagedList<T extends { id: string | number }> {
	items = $state.raw<T[]>([]);
	total = $state(0);
	loading = $state(false);
	failed = $state(false);
	#page = $state(1);
	#pageSize: number;
	#fetchPage: FetchPage<T>;

	constructor(first: PagedResult<T>, fetchPage: FetchPage<T>) {
		this.items = first.items;
		this.total = first.total;
		this.#page = first.page;
		this.#pageSize = first.pageSize;
		this.#fetchPage = fetchPage;
	}

	/** Every page is loaded. (Counted in pages: a page can come back short when a post lost its images.) */
	get done() {
		return this.#page * this.#pageSize >= this.total;
	}

	async more() {
		if (this.loading || this.done) return;
		this.loading = true;
		this.failed = false;
		try {
			const next = await this.#fetchPage(fetch, this.#page + 1);
			const seen = new Set(this.items.map((i) => i.id));
			this.items = [...this.items, ...next.items.filter((i) => !seen.has(i.id))];
			this.total = next.total;
			this.#page = next.page;
		} catch {
			this.failed = true;
		} finally {
			this.loading = false;
		}
	}
}

// The last few lists by URL, so going Back finds everything that was scrolled through, and the
// browser can put the scroll position back where it was.
const lists = new Map<string, PagedList<never>>();
const KEEP = 6;
// First pages on their way. Hovering a link preloads the page and clicking it can load it again
// before the first answer is back: both get the one request.
const pending = new Map<string, Promise<PagedList<never>>>();

/** The list for `key` (the page's URL and settings) as it was left, or its first page. */
export async function pagedList<T extends { id: string | number }>(key: string, fetch: Fetch, fetchPage: FetchPage<T>) {
	let list = lists.get(key) as PagedList<T> | undefined;
	if (list) lists.delete(key); // re-inserted below as the most recent
	else {
		let first = pending.get(key) as Promise<PagedList<T>> | undefined;
		if (!first) {
			first = fetchPage(fetch, 1).then((page) => new PagedList(page, fetchPage));
			pending.set(key, first as unknown as Promise<PagedList<never>>);
			void first.finally(() => pending.delete(key)).catch(() => {});
		}
		list = await first;
	}
	lists.set(key, list as unknown as PagedList<never>);
	if (lists.size > KEEP) lists.delete(lists.keys().next().value!);
	return list;
}
