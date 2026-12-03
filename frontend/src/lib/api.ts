import type { BoardImage } from './moodboard.js';
import { settings } from './settings.svelte.js';

export interface Image {
	url: string;
	width: number | null;
	height: number | null;
	caption: string | null;
}

export interface BookRef {
	id: number;
	title: string;
	author: string | null;
	coverUrl: string | null;
}

export interface PostSummary {
	id: string;
	title: string;
	flair: string | null;
	score: number;
	numComments: number;
	createdUtc: string;
	cover: Image;
	/** The first few images (cover first), for the card carousel. */
	images: Image[];
	imageCount: number;
	bookCount: number;
	topBooks: BookRef[];
	/** Marked NSFW on Reddit; only returned when the NSFW setting is on. */
	over18: boolean;
}

export interface Mention {
	commentId: string;
	author: string | null;
	score: number;
	body: string;
	mentionText: string;
	confidence: number;
	extractor: string;
}

export interface PostBook {
	book: BookRef;
	firstPublishYear: number | null;
	openLibraryUrl: string | null;
	mentions: number;
	votes: number;
	confidence: number;
	comments: Mention[];
}

export interface PostDetail {
	id: string;
	title: string;
	author: string | null;
	flair: string | null;
	selfText: string | null;
	score: number;
	numComments: number;
	createdUtc: string;
	permalink: string;
	images: Image[];
	books: PostBook[];
	extractedAt: string | null;
	extractedWith: string | null;
	over18: boolean;
}

export interface BookSummary {
	id: number;
	title: string;
	author: string | null;
	coverUrl: string | null;
	firstPublishYear: number | null;
	postCount: number;
	mentionCount: number;
	vibeImages: string[];
}

export interface BookDetail {
	id: number;
	title: string;
	author: string | null;
	coverUrl: string | null;
	firstPublishYear: number | null;
	openLibraryUrl: string | null;
	mentionCount: number;
	posts: { post: PostSummary; mentions: Mention[] }[];
}

export interface PagedResult<T> {
	items: T[];
	total: number;
	page: number;
	pageSize: number;
}

export interface Flair {
	name: string;
	count: number;
}

export interface Stats {
	posts: number;
	images: number;
	comments: number;
	books: number;
	recommendations: number;
	lastIngestedAt: string | null;
}

export interface Count {
	label: string;
	count: number;
}

export interface StatsDetail {
	vibes: number;
	images: number;
	comments: number;
	/** Distinct Reddit accounts that commented. */
	commenters: number;
	books: number;
	authors: number;
	recommendations: number;
	genres: number;
	firstVibeAt: string | null;
	lastIngestedAt: string | null;
	/** Every month from the first vibe to the latest ("yyyy-MM"), empty months included. */
	vibesByMonth: { month: string; vibes: number }[];
	/** The book suggested for the most different vibes. */
	mostRecommended: BookRef | null;
	topGenres: Count[];
	/** Books by decade of first publication. */
	decades: Count[];
	/** Recommendations by how they were found: "heuristic", "claude" or "openai". */
	extractors: Count[];
	llm: LlmStats;
}

/** Language-model calls made by the ingest to find books in comments. */
export interface LlmStats {
	calls: number;
	/** Threads read. */
	vibes: number;
	/** All prompt tokens, cached ones included. */
	inputTokens: number;
	cachedInputTokens: number;
	/** Completion tokens, hidden reasoning included. */
	outputTokens: number;
	/** Estimated at list price; calls to models without a known price aren't included. */
	costUsd: number;
	unpricedCalls: number;
	/** First recorded call; earlier runs weren't metered. */
	since: string | null;
	models: string[];
	byMonth: { month: string; tokens: number; costUsd: number }[];
	/** List prices in USD per million tokens the cost is estimated with. */
	inputPerMillion: number;
	cachedInputPerMillion: number;
	outputPerMillion: number;
}

export interface MoodBook {
	book: BookSummary;
	/** How many of the matching vibes this book was recommended for. */
	matchingVibes: number;
}

export interface SearchResult {
	query: string;
	vibes: PostSummary[];
	vibeCount: number;
	/** Books recommended for the matching vibes ("books that feel like …"). */
	moodBooks: MoodBook[];
	/** Books whose title or author matches. */
	books: BookSummary[];
	/** The query names a book or author, so title matches lead. */
	booksFirst: boolean;
	/** The book the query names; moodBooks are then the books recommended alongside it. */
	similarTo: BookRef | null;
}

export interface Mood {
	term: string;
	count: number;
}

type Fetch = typeof fetch;

export class ApiError extends Error {
	constructor(
		public status: number,
		message: string
	) {
		super(message);
	}
}

async function get<T>(fetch: Fetch, path: string, params?: Record<string, string | number | null | undefined>): Promise<T> {
	const query = new URLSearchParams();
	for (const [key, value] of Object.entries(params ?? {})) {
		if (value !== null && value !== undefined && value !== '') query.set(key, String(value));
	}
	// The viewer's NSFW setting applies to every list, count and search.
	if (settings.nsfw) query.set('nsfw', 'true');
	const qs = query.size ? `?${query}` : '';
	const res = await fetch(`/api${path}${qs}`);
	if (!res.ok) throw new ApiError(res.status, `${res.status} ${res.statusText} for ${path}`);
	return res.json() as Promise<T>;
}

export const api = {
	stats: (f: Fetch) => get<Stats>(f, '/stats'),
	statsDetail: (f: Fetch) => get<StatsDetail>(f, '/stats/details'),
	flairs: (f: Fetch) => get<Flair[]>(f, '/flairs'),
	posts: (f: Fetch, params: { q?: string | null; flair?: string | null; sort?: string | null; page?: number }) =>
		get<PagedResult<PostSummary>>(f, '/posts', params),
	post: (f: Fetch, id: string) => get<PostDetail>(f, `/posts/${encodeURIComponent(id)}`),
	randomPost: (f: Fetch) => get<{ id: string }>(f, '/posts/random'),
	books: (f: Fetch, params: { q?: string | null; sort?: string | null; letter?: string | null; page?: number }) =>
		get<PagedResult<BookSummary>>(f, '/books', params),
	/** Books per letter of the A–Z index: A…Z, then "#" for titles that don't start with a letter. */
	bookLetters: (f: Fetch, params: { q?: string | null }) => get<Count[]>(f, '/books/letters', params),
	book: (f: Fetch, id: number) => get<BookDetail>(f, `/books/${id}`),
	search: (f: Fetch, q: string, vibes?: number) => get<SearchResult>(f, '/search', { q, vibes }),
	moods: (f: Fetch) => get<Mood[]>(f, '/search/moods'),
	/** A random sample of images: `count` of them (50–3000; 1500 by default). */
	moodboard: (f: Fetch, count?: number) => get<BoardImage[]>(f, '/moodboard', { count })
};

/** Height / width for a card's image frame: the cover's own shape, kept from getting too wide or tall. */
export function cardRatio(cover: Image) {
	return cover.width && cover.height ? Math.min(Math.max(cover.height / cover.width, 0.6), 1.6) : 1.25;
}

export function redditCommentUrl(permalink: string, commentId: string) {
	return `${permalink.replace(/\/$/, '')}/${commentId}/`;
}

/** 1234 → "1,234", 48_213_551 → "48.2M". */
export function compactNumber(n: number) {
	if (n >= 1_000_000_000) return `${+(n / 1_000_000_000).toFixed(1)}B`;
	if (n >= 1_000_000) return `${+(n / 1_000_000).toFixed(1)}M`;
	if (n >= 10_000) return `${+(n / 1000).toFixed(1)}K`;
	return n.toLocaleString();
}

/** Dollars with enough digits to say something: $12.34, $0.42, or $0.0031 and $0.01 below a dime. */
export function usd(n: number) {
	if (n > 0 && n < 0.0001) return '<$0.0001';
	return `$${n >= 0.1 || n === 0 ? n.toFixed(2) : +n.toPrecision(2)}`;
}

export function timeAgo(iso: string) {
	const days = Math.floor((Date.now() - new Date(iso).getTime()) / 86_400_000);
	if (days < 1) return 'today';
	if (days < 30) return `${days}d ago`;
	if (days < 365) return `${Math.floor(days / 30)}mo ago`;
	return `${Math.floor(days / 365)}y ago`;
}

/** A window of the comment around the book mention, for highlighting. */
export function excerpt(body: string, mention: string, radius = 110) {
	const text = body.replace(/\s+/g, ' ').replace(/[*_]{1,2}/g, '').trim();
	const needle = mention.replace(/[*_]{1,2}/g, '').trim();
	const at = needle ? text.toLowerCase().indexOf(needle.toLowerCase()) : -1;
	if (at < 0) {
		return { before: text.length > radius * 2 ? `${text.slice(0, radius * 2)}…` : text, match: '', after: '' };
	}
	const start = Math.max(0, at - radius);
	const end = Math.min(text.length, at + needle.length + radius);
	return {
		before: (start > 0 ? '…' : '') + text.slice(start, at),
		match: text.slice(at, at + needle.length),
		after: text.slice(at + needle.length, end) + (end < text.length ? '…' : '')
	};
}
