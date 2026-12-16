<script lang="ts">
	import { amazonEnabled } from "#lib/amazon.js";
	import { compactNumber, timeAgo, usd } from "#lib/api.js";
	import BarList from "#lib/components/BarList.svelte";
	import ColumnChart from "#lib/components/ColumnChart.svelte";
	import ShelfLogo from "#lib/components/ShelfLogo.svelte";
	import { page } from "$app/state";
	import type { PageProps } from "./$types";

	let { data }: PageProps = $props();
	const s = $derived(data.stats);

	const tiles = $derived([
		{
			value: s.vibes,
			label: "Vibes",
			note: "image posts asking for books",
		},
		{
			value: s.images,
			label: "Images",
			note: "saved, in case posts get deleted",
		},
		{
			value: s.comments,
			label: "Comments",
			note: "read for book suggestions",
		},
		{ value: s.commenters, label: "Readers", note: "who chimed in" },
		{
			value: s.recommendations,
			label: "Recommendations",
			note: "a book suggested for a vibe",
		},
		{ value: s.books, label: "Books", note: "matched to Open Library" },
		{ value: s.authors, label: "Authors", note: "behind those books" },
		{ value: s.genres, label: "Genres", note: "as the posts are tagged" },
	]);

	const months = $derived(
		s.vibesByMonth.map((m) => {
			const date = new Date(`${m.month}-01T00:00:00Z`);
			const short = date.toLocaleDateString("en", {
				month: "short",
				timeZone: "UTC",
			});
			return {
				label: date.toLocaleDateString("en", {
					month: "long",
					year: "numeric",
					timeZone: "UTC",
				}),
				tick: `${short} ’${m.month.slice(2, 4)}`,
				value: m.vibes,
			};
		}),
	);
	const decades = $derived(
		s.decades.map((d) => ({
			label: d.label,
			tick: d.label === "Before 1900" ? "<1900" : d.label,
			value: d.count,
		})),
	);

	const llm = $derived(s.llm);
	// "gpt-6-luna-2026-09-22" and "gpt-6-luna" are the same model to a reader.
	const llmModels = $derived(
		[
			...new Set(
				llm.models.map((m) => m.replace(/-\d{4}-\d{2}-\d{2}$/, "")),
			),
		].join(", "),
	);
	const llmTiles = $derived([
		{
			value: compactNumber(llm.inputTokens),
			label: "Tokens read",
			note: llm.cachedInputTokens
				? `${Math.round((llm.cachedInputTokens / llm.inputTokens) * 100)}% of them served from cache`
				: "threads and instructions sent",
		},
		{
			value: compactNumber(llm.outputTokens),
			label: "Tokens written",
			note: "answers, reasoning included",
		},
		{
			value: usd(llm.costUsd),
			label: "Estimated cost",
			note: "at list price",
		},
		{
			value: llm.vibes ? usd(llm.costUsd / llm.vibes) : "–",
			label: "Per vibe",
			note: `${llm.vibes.toLocaleString()} threads read`,
		},
	]);
	const tokenMonths = $derived(
		llm.byMonth.map((m) => {
			const date = new Date(`${m.month}-01T00:00:00Z`);
			return {
				label: date.toLocaleDateString("en", {
					month: "long",
					year: "numeric",
					timeZone: "UTC",
				}),
				tick: `${date.toLocaleDateString("en", { month: "short", timeZone: "UTC" })} ’${m.month.slice(2, 4)}`,
				value: m.tokens,
			};
		}),
	);

	const byModel = $derived(
		s.extractors
			.filter((e) => e.label !== "heuristic")
			.reduce((sum, e) => sum + e.count, 0),
	);
	const modelShare = $derived(
		s.recommendations ? Math.round((byModel / s.recommendations) * 100) : 0,
	);
</script>

<svelte:head><title>Stats · VibLib</title></svelte:head>

<section class="hero container">
	<div class="shelf"><ShelfLogo large /></div>
	<h1>The shelf, by the numbers</h1>
	<p class="muted">
		Everything here comes from r/BooksThatFeelLikeThis, where people post a
		few images with a mood and everyone else suggests books that feel like
		it. This is how much of that has been collected so far{#if s.lastIngestedAt},
			last updated {timeAgo(s.lastIngestedAt)}{/if}. VibLib is open source;
		you can explore the code on
		<a href="https://github.com/nor0x/viblib" target="_blank" rel="noreferrer">GitHub</a>.
	</p>
</section>

<section class="container tiles">
	{#each tiles as t (t.label)}
		<div class="tile">
			<div class="label">{t.label}</div>
			<div class="value">{t.value.toLocaleString()}</div>
			<div class="note">{t.note}</div>
		</div>
	{/each}
</section>

<section class="container charts">
	{#if months.length > 1}
		<article class="card wide">
			<h2>Vibes per month</h2>
			<p class="muted">When the posts were made on Reddit.</p>
			<ColumnChart columns={months} unit="vibes" title="Month" />
		</article>
	{/if}
	{#if s.topGenres.length}
		<article class="card">
			<h2>Genres</h2>
			<p class="muted">Vibes by the flair they were posted with.</p>
			<BarList
				unit="vibes"
				rows={s.topGenres.map((g) => ({
					label: g.label,
					value: g.count,
					href: `/?flair=${encodeURIComponent(g.label)}`,
				}))}
			/>
		</article>
	{/if}
	{#if decades.length > 1}
		<article class="card">
			<h2>When the books came out</h2>
			<p class="muted">
				Recommended books by decade of first publication.
			</p>
			<ColumnChart columns={decades} unit="books" title="Decade" />
		</article>
	{/if}
</section>

<section class="container llm">
	<h2>Tokens &amp; cost</h2>
	{#if llm.calls}
		<p class="muted lead">
			Every ingest run records the tokens the API reports for each thread
			it sends to {llmModels}. The cost is estimated at list price: {usd(
				llm.inputPerMillion,
			)} per million input tokens ({usd(llm.cachedInputPerMillion)}
			when cached) and {usd(llm.outputPerMillion)} per million output tokens.
			Tracked since
			{new Date(llm.since!).toLocaleDateString("en", {
				day: "numeric",
				month: "long",
				year: "numeric",
			})}{#if llm.unpricedCalls};
				{llm.unpricedCalls.toLocaleString()} calls to other models aren’t
				priced{/if}.
		</p>
		<div class="tiles">
			{#each llmTiles as t (t.label)}
				<div class="tile">
					<div class="label">{t.label}</div>
					<div class="value">{t.value}</div>
					<div class="note">{t.note}</div>
				</div>
			{/each}
		</div>
		{#if tokenMonths.length > 1}
			<article class="card">
				<h3>Tokens per month</h3>
				<p class="muted">Input and output, by when the ingest ran.</p>
				<ColumnChart
					columns={tokenMonths}
					unit="tokens"
					title="Month"
				/>
			</article>
		{/if}
	{:else}
		<p class="muted lead">
			Token use and cost are recorded from the next ingest run that reads
			threads with a language model.
		</p>
	{/if}
</section>

<section class="container prose">
	<h2>How the shelf gets filled</h2>
	<ol>
		<li>
			<strong>Collect the posts.</strong> New image posts from the
			subreddit come in every day through the
			<a
				href="https://github.com/ArthurHeitmann/arctic_shift"
				target="_blank"
				rel="noreferrer"
			>
				Arctic Shift
			</a>
			Reddit archive. Only posts with a real discussion under them make it
			in.
		</li>
		<li>
			<strong>Read the comments.</strong> Each post's whole comment thread
			is saved. Posts younger than a week get checked again twice a day, because
			the good suggestions often arrive late.
		</li>
		<li>
			<strong>Keep the images.</strong> Images are stored here too, so a vibe
			stays even if the original post is deleted.
		</li>
		<li>
			{#if modelShare > 0}
				<strong>Spot the books.</strong> A language model{#if llmModels}
					({llmModels}){/if} reads each thread and picks out the books
				people suggest, even casual ones like “evelyn hugo is so dark green”.
				Every title is then matched to
				<a
					href="https://openlibrary.org"
					target="_blank"
					rel="noreferrer"
				>
					Open Library
				</a>, which also catches duplicates and provides the covers.
				{#if modelShare < 100}
					{modelShare}% of the recommendations here were found that
					way; the rest by spotting titles and authors in the text.
				{/if}
			{:else}
				<strong>Spot the books.</strong> Titles and authors are picked
				out of each comment and matched to
				<a
					href="https://openlibrary.org"
					target="_blank"
					rel="noreferrer"
				>
					Open Library
				</a>, which also catches duplicates and provides the covers.
			{/if}
		</li>
		<li>
			<strong>Rank them.</strong> Books in a vibe are ordered by votes: every
			comment that mentions a book counts once, plus its upvotes.
		</li>
	</ol>
</section>

<section class="container prose about">
	<h2>Who made this</h2>
	<p>
		Hey, I’m <a
			href="https://johnnys.page"
			target="_blank"
			rel="noreferrer"
		>
			Johnny 👋
		</a>. I enjoy reading, and a place for inspiration to find my next book
		is the subreddit
		<a
			href="https://www.reddit.com/r/BooksThatFeelLikeThis"
			target="_blank"
			rel="noreferrer"
		>
			r/BooksThatFeelLikeThis
		</a>, for those who don't know it - it’s a community where people post
		images that evoke a certain mood or aesthetic, and others suggest books
		that match that vibe. I think the curation and crowd-sourced
		recommendations there are amazing - like a hive mind of book lovers.
		I've always wished there was a tidier way to dig through all of it:
		every vibe in one place, the books sorted out, searchable by mood. An
		easy to browse shelf of vibes and the books that feel like them - that’s
		what VibLib is.
	</p>
	<p>
		Big thanks to everyone on the sub who posts and recommends. All the good
		taste here is yours. VibLib is a fan project and isn’t affiliated with
		Reddit or the subreddit’s moderators.
	</p>
	{#if amazonEnabled}
		<p>
			The Amazon links next to books are affiliate links: as an Amazon
			Associate I earn from qualifying purchases. It costs you nothing extra
			and helps pay for the AI that picks the books out of all those comments.
		</p>
	{/if}
	<p>
		<strong>Have fun out there</strong>, and if you find a vibe that’s
		missing or a book that’s misidentified, please send me a
		<a href="mailto:message@johnnys.page">message@johnnys.page</a> and I’ll fix
		it. Thanks!
	</p>
</section>

<style>
	.hero {
		padding-top: 44px;
		padding-bottom: 22px;
	}
	/* The bookshelf, big: up to 380px, never wider than the column. */
	.shelf {
		display: flex;
		margin-bottom: 28px;
		--shelf-w: min(100%, 380px);
	}
	h1 {
		font-size: clamp(34px, 5vw, 56px);
	}
	.hero p {
		margin: 10px 0 0;
		max-width: 680px;
		font-size: 16px;
	}
	/* Eight tiles: four across, two on phones. */
	.tiles {
		display: grid;
		grid-template-columns: repeat(4, 1fr);
		gap: 12px;
	}
	@media (max-width: 760px) {
		.tiles {
			grid-template-columns: repeat(2, 1fr);
			gap: 8px;
		}
		.tile .value {
			font-size: 24px;
		}
	}
	.tile {
		padding: 14px 16px;
		border: 1px solid var(--line);
		border-radius: var(--radius);
		background: var(--card);
	}
	.tile .label {
		font-size: 13px;
		font-weight: 600;
		color: var(--ink-2);
	}
	.tile .value {
		margin: 2px 0;
		font-size: 30px;
		font-weight: 600;
		letter-spacing: -0.02em;
		line-height: 1.2;
	}
	.tile .note {
		font-size: 12px;
		color: var(--ink-3);
	}
	.charts {
		display: grid;
		grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr));
		gap: 16px;
		margin-top: 28px;
	}
	.card {
		padding: 20px 22px;
		border-radius: var(--radius);
		background: var(--card);
		box-shadow: var(--shadow);
		min-width: 0;
	}
	.card.wide {
		grid-column: 1 / -1;
	}
	.card h2 {
		font-size: 20px;
	}
	.card > p {
		margin: 4px 0 16px;
		font-size: 13px;
	}
	.llm {
		margin-top: 48px;
	}
	.llm h2 {
		font-size: 26px;
	}
	.llm .lead {
		max-width: 760px;
		margin: 8px 0 16px;
	}
	.llm .card {
		margin-top: 16px;
	}
	.card h3 {
		font-size: 20px;
	}
	.prose {
		margin-top: 48px;
	}
	.prose > * {
		max-width: 760px;
	}
	.prose h2 {
		font-size: 26px;
		margin-bottom: 12px;
	}
	.prose ol {
		margin: 0;
		padding-left: 22px;
		display: grid;
		gap: 10px;
	}
	.prose li::marker {
		font-family: var(--serif);
		font-weight: 600;
		color: var(--accent);
	}
	.prose p {
		margin: 0 0 12px;
	}
	.about {
		padding-bottom: 12px;
	}
	.hero a,
	.about a,
	.prose li a {
		color: var(--accent);
	}
</style>
