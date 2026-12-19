<p align="center">
  <img src="art/logo/logo_light_hover.png" alt="VibLib" width="360" />
</p>

# VibLib

**Find your next book by the way it feels.**

## Welcome

Welcome to VibLib! Explore books through moods, images, and the readers who connect them.
Inspired by [r/BooksThatFeelLikeThis](https://www.reddit.com/r/BooksThatFeelLikeThis/), where people
share an image and ask for books with the same feeling, VibLib turns those recommendations into
a browsable, searchable library of vibes.

[Explore VibLib →](https://viblib.johnnys.page)

![VibLib homepage showing a collage of visual moods and the heading “Books that feel like this.”](art/screenshots/home.png)

## What is VibLib?

VibLib is a visual book-discovery app and archive. Browse image-led recommendations, search for
a mood or a book, get lost in an endless moodboard, or let a random vibe surprise you.

A .NET pipeline collects posts and book recommendations into SQLite, matches books with Open
Library, and powers a SvelteKit frontend. Book extraction works locally with free heuristics;
Claude and OpenAI are optional. Reddit posts, images, and book covers come from third parties;
their availability here does not grant redistribution rights.

## Project structure

```
frontend/   SvelteKit + TypeScript single-page app
backend/
  src/VibLib.Core     data model (EF Core + SQLite), sources, extraction, pipeline
  src/VibLib.Ingest   CLI that runs the pipeline
  src/VibLib.Api      ASP.NET Core minimal API (also serves images, covers and the built frontend)
  tests/VibLib.Tests  xUnit tests for extraction and matching
data/       created on first run: vibeshelf.db, images/, covers/
```

## Running it

Requirements: .NET 10 SDK, Node 22+.

```bash
# 1. Fill the database (posts from the last 30 days by default, see --help)
dotnet run --project backend/src/VibLib.Ingest -- run --after 2026-06-01 --min-comments 25 --max-posts 300

# 2. API on http://localhost:5087
dotnet run --project backend/src/VibLib.Api

# 3. Frontend dev server on http://localhost:5173 (proxies /api, /images, /covers to the API)
cd frontend && npm install && npm run dev
```

For a single deployable, run `npm run build:api` in `frontend/`. That copies the static build into
the API's `wwwroot`, and the API then serves the app with an SPA fallback.

Set `AMAZON_TAG` (an Amazon.com Associates tracking ID) when building to add Amazon links to books,
plus the affiliate disclosure on the stats page. With `AMAZON_TAG_DE` (an Amazon.de tracking ID) as
well, readers whose time zone is in Germany, Austria, Switzerland, Liechtenstein or Luxembourg get
amazon.de links instead. Without a tag, no Amazon links are shown. The deploy workflow reads both
from repository variables or secrets.

## The pipeline

`VibLib.Ingest <command>`. Every stage only picks up unfinished work, so you can stop it with
Ctrl+C, re-run it, or schedule `run` from cron.

| Stage      | What it does |
|------------|--------------|
| `sync`     | Pages through the subreddit's posts and keeps image posts (galleries and single images) that aren't removed and have at least `--min-comments` comments. Re-syncing refreshes scores. |
| `comments` | Fetches each post's full comment tree. Posts under a week old are re-fetched every 12h while their threads are still growing. |
| `images`   | Downloads every image (Reddit's ≤1080px preview when available) to `data/images`, so the archive survives deleted posts. |
| `extract`  | Finds book mentions in comments and matches them to Open Library works (see below). |
| `covers`   | Caches Open Library covers for recommended books in `data/covers`, most-recommended first. Open Library rejects bursts, so it downloads about 2 a second and, when told to slow down, pauses as long as asked (or 30 s doubling up to 10 min). Ids that turn out to have no image are dropped, and those books show a generated cover. |
| `run`      | All of the above, in order. |

**Data source.** Reddit's JSON API returns 403 to unauthenticated server traffic, so posts and
comments come from the [Arctic Shift](https://github.com/ArthurHeitmann/arctic_shift) Reddit
archive, which mirrors posts, comments and gallery metadata with no key. Everything source-specific
lives in `ArcticShiftClient`. To switch to Reddit's OAuth API later, replace that class.

### Finding books in comments

Comments are casual ("Firestarter.", "*The Snow Child* by Eowyn Ivey hits some of these",
"tangerine by christine mangan"). There are two extractors:

- **`heuristic`** (default, free). `HeuristicCandidateExtractor` deliberately over-generates
  candidates: "Title by Author" and "Title – Author", *emphasized* and "quoted" titles, short lines
  and lists in direct replies, and Title Case runs inside sentences. `BookResolver` then searches
  Open Library for each candidate. The weaker the evidence, the closer and more popular the match
  has to be:

  | Evidence             | Title similarity | Also requires              | Confidence |
  |----------------------|------------------|----------------------------|------------|
  | Title by Author      | ≥ 0.80           | author surname matches     | 0.90       |
  | *emphasis* / "quote" | ≥ 0.90           | ≥ 15 reading-log entries   | 0.75       |
  | short line / list    | ≥ 0.92           | ≥ 25 reading-log entries   | 0.65       |
  | Title Case run       | ≥ 0.95           | ≥ 50 reading-log entries   | 0.55       |

  Phrases made only of conversational words ("Me too!", "This def fits") are dropped first. The UI
  labels matches below 0.7 as "loose match".
- **`claude`** / **`openai`** (language models). Each thread goes to the model in one request, which
  returns structured JSON (shared prompt and schema in `LlmExtraction`). This catches what heuristics
  miss, like "evelyn hugo is so dark green" → *The Seven Husbands of Evelyn Hugo*. Open Library then
  only adds covers and canonical names.
  - `claude` needs `ANTHROPIC_API_KEY`; default model `claude-opus-5-5`, with server-side refusal
    fallback.
  - `openai` needs `OPENAI_API_KEY`; default model `gpt-6-luna` (OpenAI's model for high-volume
    tasks), via Chat Completions with a strict JSON schema and low reasoning effort.

  `--extractor auto` (the default) picks Claude, then OpenAI, then the heuristics, depending on which
  keys are set. `--model` overrides the model. When a language model runs, it also re-extracts posts
  the heuristics handled earlier, so adding a key upgrades the existing archive (most upvoted
  first). A rejected key or exhausted quota stops the run with exit code 2 instead of silently
  extracting nothing.

**Token use is recorded.** Every language-model call is saved to the `LlmUsage` table as soon as it
returns: the model, input tokens (and how many were cached), output tokens, and an estimated cost.
Only gpt-6-luna is priced (`LlmPricing`: $0.10 / $0.01 cached / $0.50 per million input / cached
input / output tokens); calls to other models are saved without a cost. Since the table lives in
`vibeshelf.db`, the numbers travel with the database to the live site, and the Ingest workflow's
summary lists this run's calls, tokens and cost, plus the cost to date.

**Extraction is incremental.** Comments are marked once extracted, and a thread that gains comments
only sends the new ones to the extractor, with the earlier comments they reply to as context.
Re-sending whole threads used about 3× the input tokens, because threads keep growing for days.
Quoted text and link targets are stripped before sending.

**Books are de-duplicated** by Open Library work, and also by main title + author surname. Open
Library has duplicate works for many books ("Blood Over Bright Haven" by "M.L. Wang" and
"M. L. Wang"); these are folded into one book at insert time and at the start of every extract run.

Open Library lookups are cached in the `BookLookups` table, so re-running extraction (`extract --force`)
only queries new titles. Open Library search is slow (about 2–3 s per query), so the first
extraction over a few hundred busy threads takes a while. Lookups run 6 at a time.

## Deploying to MonsterASP

Two GitHub Actions workflows, sharing `.github/scripts/sftp.sh`:

- **`deploy.yml`** runs on every push to `main`. It tests the backend, type-checks and builds the
  frontend, and publishes a self-contained **win-x86** build (the MonsterASP app pool is 32-bit).
  Then it takes the site offline with `app_offline.htm`, backs up the database as a workflow
  artifact, mirrors the release to `/wwwroot` over SFTP (never touching `App_Data/`), and brings the
  site back up. The app applies any new EF Core migrations on startup. Its `cloudflare` job then
  publishes the public site, see [Cloudflare in front](#cloudflare-in-front).
- **`ingest.yml`** runs daily (and on demand, with inputs for backfilling). MonsterASP can't run
  background jobs, so the pipeline runs on GitHub. It downloads the live `vibeshelf.db`, ingests new
  posts, comments, images, books and covers, and stops cleanly after `time_limit` minutes. It then
  uploads only the new images and covers, in parallel and skipping files already on the server;
  this is safe while the site is up, since the live database doesn't reference them yet. A second
  job holding the same `deploy` lock briefly takes the site offline to swap in the database.
  If that last step fails, run **Ingest** again with `continue_run` set to the failed run's ID. It
  continues from that run's database instead of redoing the work.
  Each run's summary page (`.github/scripts/ingest-summary.sh`) describes the run: what started it,
  its settings, the extractor, and whether it finished or hit the time limit. It also shows what was
  ingested: before/after counts, the new posts, the books recommended most, model tokens and cost,
  and once the publish job is done, the live site's totals.

### Running the ingest from your own machine

`scripts/ingest-live.sh` (macOS/Linux) and `scripts/ingest-live.ps1` (Windows) do what the Ingest
workflow does, without the 6-hour job limit, which helps for big backfills. They download the live
database, run the pipeline with your options, upload new images and covers, and swap the database
in:

```bash
cp .env.example .env    # fill in the MonsterASP login and OPENAI_API_KEY
scripts/ingest-live.sh --after 2025-01-01 --min-comments 50 --time-limit 240
```

The work happens in `data-live/` (not committed), and Ctrl+C stops cleanly. Two safeguards keep
local runs and the scheduled workflow from overwriting each other:

- **Lock**: `pull` takes `App_Data/ingest.lock` on the server. While anyone holds it, other runs
  skip instead of starting. A crashed run's lock expires after 8 hours, or you can clear it with
  `dotnet run --project backend/src/VibLib.Ingest -- unlock --force`.
- **Version check**: every `push` writes a new `App_Data/data-version`. A push refuses (exit 3) if
  the version changed since its `pull`, i.e. if someone else published in between.

The same `pull` / `push` commands (`push --files-only` / `--database-only`) run in the workflow.

On the server everything lives in `/wwwroot/App_Data` (`DataDirectory` in `appsettings.Production.json`).

Configure in the repository settings:

| Kind | Name | |
|---|---|---|
| secret | `MONSTERASP_HOST`, `MONSTERASP_USERNAME`, `MONSTERASP_PASSWORD` | SFTP login. Until these exist, pushes only build and test, and the ingest is skipped. |
| variable or secret | `MONSTERASP_URL` | site URL, enables the smoke tests |
| secret (optional) | `CLOUDFLARE_API_TOKEN` | publishes the public site to Cloudflare, see below. Without it, that job is skipped. |
| secret (optional) | `OPENAI_API_KEY` or `ANTHROPIC_API_KEY` | use a language model for book extraction in the ingest (Claude wins if both are set; the manual **Ingest** run has an `extractor` input to choose) |

For the first fill, run **Ingest** manually with `after` set to a past date (for example `2026-06-01`).
Each run uploads what it finished within its time limit, so re-run it (or let the schedule
continue) until the summary shows no posts waiting for extraction.

### Cloudflare in front

`viblib.johnnys.page` is the `viblib` Cloudflare Worker (`cloudflare/`). The SvelteKit build is
served from Cloudflare as Workers static assets, and only `/api/*` runs `cloudflare/worker.js`,
which forwards it to MonsterASP. Static asset requests are free and don't count towards the Workers
free plan's 100,000 requests a day; proxying every request, as an earlier version did, used that up
in a busy day. `frontend/static/_headers` lets browsers keep the fingerprinted `/_app/immutable/`
files for a year.

The `cloudflare` job in `deploy.yml` builds the frontend with `SITE_URL=https://viblib.johnnys.page`
and runs `wrangler deploy`. It needs a `CLOUDFLARE_API_TOKEN` secret, made from the **Edit
Cloudflare Workers** token template. By hand:

```bash
SITE_URL=https://viblib.johnnys.page npm run build --prefix frontend   # plus AMAZON_TAG / AMAZON_TAG_DE
cd cloudflare && npx wrangler deploy
```

## Search

`/search` finds vibes, books and moods in one place. It's backed by SQLite FTS5 tables
(`PostSearch`, `BookSearch`) with Porter stemming and prefix matching, so "autum" finds autumn and
"rainy" also finds rain. The ingest pipeline rebuilds the index at the end of every command (or run
`index`).

- **Vibes** are matched on title, genre flair, description and image captions, ranked by relevance
  with a nudge for upvotes. Comments are left out: "rain" appears in the comments of 8× as many
  posts as it describes.
- **Books that feel like …**: for a mood, the books recommended for the matching vibes. For a book
  title, the books recommended alongside it in the same threads.
- **Books** whose title or author contains every word of the query.
- **Mood suggestions** (`/api/search/moods`) list only mood words that match at least 3 vibes.

## Moodboard

`/moodboard` is an endless wall of post images you can drag around (with momentum), pinch or
Ctrl+scroll to zoom, and tap an image to see the books recommended for its vibe.

- **Layout** (`src/lib/moodboard.ts`): masonry columns generated on demand in every direction from
  a seeded shuffle of `/api/moodboard` (a random sample of up to 1,500 images). Column c, position
  k shows image (c·stride + k) mod N. The stride is chosen so nearby columns are far apart in that
  order, so no screen shows the same image twice. Only tiles near the viewport are rendered.
- **Thumbnails**: `/thumbs/{file}` serves 400 px JPEGs made with SkiaSharp on first request and kept
  in `data/thumbs`. A background job pre-makes missing ones after startup, one at a time
  (`Thumbnails:Warm=false` turns it off). Tiles switch to the full image when zoomed in close.

## Stats

`/stats` shows how much has been collected (vibes, images, comments, books, authors, …), charts of
vibes per month, genres, publication decades, the
tokens and estimated cost of book extraction, a short description of the pipeline, and who made
the site. A ticker under the home page heading scrolls
through the headline numbers and links there. Everything counts only what the site shows, so the
numbers match the vibe and book pages.

## API

| Endpoint | |
|---|---|
All list, count and search endpoints hide posts marked NSFW on Reddit unless called with
`?nsfw=true`. The site sends that everywhere once a visitor turns on "Show NSFW vibes" on the
search page (under the mood tags), which asks for confirmation the first time.

| `GET /api/stats` | counts |
| `GET /api/stats/details` | counts and chart data for `/stats` and the home page ticker (cached 30 min) |
| `GET /api/flairs` | post flairs with counts |
| `GET /api/posts?q=&flair=&sort=top\|books\|discussed\|new&page=` | vibe grid |
| `GET /api/posts/{id}` | images and ranked books, with the comments that mention them |
| `GET /api/posts/random` | a random post that has recommendations |
| `GET /api/books?q=&sort=popular\|mentions\|title&page=` | books by number of vibes |
| `GET /api/books/{id}` | a book and every vibe it was recommended for |
| `GET /api/search?q=&vibes=` | vibes, "books that feel like", and title/author matches |
| `GET /api/search/moods` | mood words with how many vibes each matches |
| `GET /api/moodboard?count=` | random sample of images for the moodboard |
| `GET /thumbs/{file}` | 400 px thumbnail of a post image |

Books in a post are ranked by votes: each mentioning comment counts once, plus its upvotes.

## Tests

```bash
dotnet test backend/tests/VibLib.Tests
cd frontend && npm run check
```

## License

VibLib's code is available under the [MIT License](LICENSE). Third-party posts, images, and book
covers may have separate rights and are not covered by that license.

<p align="center">
  <img src="art/logo/icon.png" alt="VibLib plant icon" width="96" />
</p>
