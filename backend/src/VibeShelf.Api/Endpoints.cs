using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;
using VibeShelf.Core.Search;

namespace VibeShelf.Api;

public record ImageDto(string Url, int? Width, int? Height, string? Caption);
public record BookRefDto(int Id, string Title, string? Author, string? CoverUrl);
public record PostSummaryDto(
    string Id, string Title, string? Flair, int Score, int NumComments, DateTimeOffset CreatedUtc,
    ImageDto Cover, IReadOnlyList<ImageDto> Images, int ImageCount, int BookCount, IReadOnlyList<BookRefDto> TopBooks, bool Over18);
public record MentionDto(string CommentId, string? Author, int Score, string Body, string MentionText, double Confidence, string Extractor);
public record PostBookDto(BookRefDto Book, int? FirstPublishYear, string? OpenLibraryUrl, int Mentions, int Votes, double Confidence, IReadOnlyList<MentionDto> Comments);
public record PostDetailDto(
    string Id, string Title, string? Author, string? Flair, string? SelfText, int Score, int NumComments,
    DateTimeOffset CreatedUtc, string Permalink, IReadOnlyList<ImageDto> Images, IReadOnlyList<PostBookDto> Books,
    DateTimeOffset? ExtractedAt, string? ExtractedWith, bool Over18);
public record BookSummaryDto(int Id, string Title, string? Author, string? CoverUrl, int? FirstPublishYear, int PostCount, int MentionCount, IReadOnlyList<string> VibeImages);
public record BookPostDto(PostSummaryDto Post, IReadOnlyList<MentionDto> Mentions);
public record BookDetailDto(int Id, string Title, string? Author, string? CoverUrl, int? FirstPublishYear, string? OpenLibraryUrl, int MentionCount, IReadOnlyList<BookPostDto> Posts);
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
public record FlairDto(string Name, int Count);
public record StatsDto(int Posts, int Images, int Comments, int Books, int Recommendations, DateTimeOffset? LastIngestedAt);
public record MoodBookDto(BookSummaryDto Book, int MatchingVibes);
/// <param name="BooksFirst">The query names a book or author, so title matches lead.</param>
/// <param name="SimilarTo">The book the query names; MoodBooks are then books recommended alongside it.</param>
public record SearchResultDto(
    string Query, IReadOnlyList<PostSummaryDto> Vibes, int VibeCount, IReadOnlyList<MoodBookDto> MoodBooks,
    IReadOnlyList<BookSummaryDto> Books, bool BooksFirst, BookRefDto? SimilarTo);
public record MoodDto(string Term, int Count);
public record CountDto(string Label, int Count);
/// <param name="Month">"yyyy-MM" of the Reddit post date.</param>
public record MonthDto(string Month, int Vibes);
/// <param name="MostRecommended">The book suggested for the most different vibes.</param>
/// <param name="Extractors">Recommendations by how they were found: "heuristic", "claude" or "openai".</param>
public record StatsDetailDto(
    int Vibes, int Images, int Comments, int Commenters, int Books, int Authors, int Recommendations, int Genres,
    DateTimeOffset? FirstVibeAt, DateTimeOffset? LastIngestedAt,
    IReadOnlyList<MonthDto> VibesByMonth, BookRefDto? MostRecommended, IReadOnlyList<CountDto> TopGenres, IReadOnlyList<CountDto> Decades, IReadOnlyList<CountDto> Extractors, LlmStatsDto Llm);
/// <summary>Language-model calls made by the ingest, all of them (NSFW or not, the tokens were spent).</summary>
/// <param name="Vibes">Threads read.</param>
/// <param name="CostUsd">Estimated at list price; calls to models without a known price aren't included.</param>
/// <param name="Since">First recorded call; earlier runs weren't metered.</param>
public record LlmStatsDto(
    int Calls, int Vibes, long InputTokens, long CachedInputTokens, long OutputTokens, double CostUsd, int UnpricedCalls,
    DateTimeOffset? Since, IReadOnlyList<string> Models, IReadOnlyList<LlmMonthDto> ByMonth,
    double InputPerMillion, double CachedInputPerMillion, double OutputPerMillion);
/// <param name="Month">"yyyy-MM" of the calls.</param>
public record LlmMonthDto(string Month, long Tokens, double CostUsd);
public record MoodboardImageDto(string PostId, string Title, string Thumb, string Full, int Width, int Height);

public static class Endpoints
{
    /// <summary>Where images, thumbs and covers are served from: the blob container in production, "" (this app) locally.</summary>
    private static string _mediaBase = "";

    public static void MapVibeShelfApi(this WebApplication app, string mediaBase)
    {
        _mediaBase = mediaBase.TrimEnd('/');
        var api = app.MapGroup("/api");

        api.MapGet("/stats", async (VibeShelfDb db, bool? nsfw) =>
        {
            var shown = Shown(nsfw == true);
            return new StatsDto(
            await VisiblePosts(db, nsfw == true).CountAsync(),
            await db.PostImages.CountAsync(i => i.LocalFile != null),
            await db.Comments.CountAsync(),
            await db.Books.CountAsync(b => b.Recommendations.AsQueryable().Any(shown)),
            await db.Recommendations.CountAsync(),
            await db.Posts.MaxAsync(p => (DateTimeOffset?)p.IngestedAt));
        });

        // Numbers and charts for the stats page and the home page ticker. Everything counted here is
        // what the site shows (visible posts only), so it agrees with the book and vibe pages.
        api.MapGet("/stats/details", async (VibeShelfDb db, IMemoryCache cache, bool? nsfw) =>
            await cache.GetOrCreateAsync(nsfw == true ? "stats-details-nsfw" : "stats-details", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
                var all = nsfw == true;
                var shown = Shown(all);
                var posts = await VisiblePosts(db, all).Select(p => new { p.CreatedUtc, p.Flair }).ToListAsync();
                var recs = await db.Recommendations.Where(shown).Select(r => new { r.PostId, r.BookId, r.Extractor }).ToListAsync();
                // A subquery, not bookIds.Contains(...): EF sends one SQL parameter per id, and SQLite
                // refuses more than 32,766, which the catalog passed with the 2025 backfill.
                var books = await db.Books.AsNoTracking().Where(b => b.Recommendations.AsQueryable().Any(shown)).ToDictionaryAsync(b => b.Id);
                var comments = db.Comments.Where(c => (all || !c.Post!.Over18) && c.Post!.Images.Any(i => i.LocalFile != null));

                var vibesPerBook = recs.GroupBy(r => r.BookId)
                    .Select(g => (Book: books[g.Key], Vibes: g.Select(r => r.PostId).Distinct().Count(), Mentions: g.Count()))
                    .ToList();
                // "M.L. Wang" and "M. L. Wang" are one author.
                var authors = books.Values.Where(b => !string.IsNullOrWhiteSpace(b.Author))
                    .Select(b => TextNormalizer.NormalizeAuthor(b.Author)).Distinct().Count();
                var months = posts.GroupBy(p => p.CreatedUtc.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Count());
                var genres = posts.Where(p => p.Flair is not null and not "None/Any").GroupBy(p => p.Flair!).ToList();

                return new StatsDetailDto(
                    posts.Count,
                    await db.PostImages.CountAsync(i => i.LocalFile != null && (all || !i.Post!.Over18)),
                    await comments.CountAsync(),
                    await comments.Where(c => c.Author != null && c.Author != "[deleted]").Select(c => c.Author).Distinct().CountAsync(),
                    books.Count,
                    authors,
                    recs.Count,
                    genres.Count,
                    posts.Count > 0 ? posts.Min(p => p.CreatedUtc) : null,
                    await db.Posts.MaxAsync(p => (DateTimeOffset?)p.IngestedAt),
                    MonthRange(months.Keys).Select(m => new MonthDto(m, months.GetValueOrDefault(m))).ToList(),
                    vibesPerBook.OrderByDescending(b => b.Vibes).ThenByDescending(b => b.Mentions)
                        .Select(b => ToRef(b.Book)).FirstOrDefault(),
                    genres.OrderByDescending(g => g.Count()).Take(10).Select(g => new CountDto(g.Key, g.Count())).ToList(),
                    // Classics spread thinly over centuries, so everything before 1900 is one bar.
                    vibesPerBook.Where(b => b.Book.FirstPublishYear is > 0).GroupBy(b => Math.Max(b.Book.FirstPublishYear!.Value / 10 * 10, 1890))
                        .OrderBy(g => g.Key).Select(g => new CountDto(g.Key < 1900 ? "Before 1900" : $"{g.Key}s", g.Count())).ToList(),
                    recs.GroupBy(r => r.Extractor.Split(':')[0]).OrderByDescending(g => g.Count())
                        .Select(g => new CountDto(g.Key, g.Count())).ToList(),
                    await LlmStatsAsync(db));
            }));

        api.MapGet("/flairs", async (VibeShelfDb db, bool? nsfw) =>
            (await VisiblePosts(db, nsfw == true).Where(p => p.Flair != null && p.Flair != "None/Any")
                .GroupBy(p => p.Flair!)
                .Select(g => new FlairDto(g.Key, g.Count()))
                .ToListAsync())
            .OrderByDescending(f => f.Count).ToList());

        api.MapGet("/posts", async (VibeShelfDb db, string? q, string? flair, string? sort, int? page, int? pageSize, bool? nsfw) =>
        {
            var size = Math.Clamp(pageSize ?? 48, 1, 100);
            var p = Math.Max(page ?? 1, 1);
            var query = VisiblePosts(db, nsfw == true);
            List<string>? ranked = null;
            if (!string.IsNullOrWhiteSpace(q))
            {
                ranked = (await SearchIndex.SearchPostsAsync(db, q, 2000)).Select(h => h.Id).ToList();
                query = query.Where(x => ranked.Contains(x.Id));
            }
            if (!string.IsNullOrWhiteSpace(flair)) query = query.Where(x => x.Flair == flair);
            if (ranked is not null && sort is null or "relevance")
            {
                var matching = (await query.Select(x => x.Id).ToListAsync()).ToHashSet();
                var pageIds = ranked.Where(matching.Contains).Skip((p - 1) * size).Take(size).ToList();
                return new PagedResult<PostSummaryDto>(await PostSummaries(db, pageIds), matching.Count, p, size);
            }
            var ordered = sort switch
            {
                "new" => query.OrderByDescending(x => x.CreatedUtc),
                "books" => query.OrderByDescending(x => x.Recommendations.Select(r => r.BookId).Distinct().Count()).ThenByDescending(x => x.Score),
                "discussed" => query.OrderByDescending(x => x.NumComments),
                _ => query.OrderByDescending(x => x.Score),
            };
            // Ties broken by id, so the pages the app scrolls through never repeat or skip a post.
            query = ordered.ThenBy(x => x.Id);
            var total = await query.CountAsync();
            var ids = await query.Skip((p - 1) * size).Take(size).Select(x => x.Id).ToListAsync();
            return new PagedResult<PostSummaryDto>(await PostSummaries(db, ids), total, p, size);
        });

        api.MapGet("/posts/random", async (VibeShelfDb db, bool? nsfw) =>
        {
            var id = await VisiblePosts(db, nsfw == true).Where(p => p.Recommendations.Any())
                .OrderBy(_ => EF.Functions.Random()).Select(p => p.Id).FirstOrDefaultAsync();
            return id is null ? Results.NotFound() : Results.Ok(new { id });
        });

        api.MapGet("/posts/{id}", async (VibeShelfDb db, string id) =>
        {
            var post = await db.Posts.Include(p => p.Images.OrderBy(i => i.Position)).FirstOrDefaultAsync(p => p.Id == id);
            if (post is null) return Results.NotFound();

            var recs = await db.Recommendations.Where(r => r.PostId == id)
                .Select(r => new
                {
                    r.Book,
                    r.CommentId,
                    r.Comment!.Author,
                    r.Comment.Score,
                    r.Comment.Body,
                    r.MentionText,
                    r.Confidence,
                    r.Extractor,
                })
                .ToListAsync();

            var books = recs.GroupBy(r => r.Book!.Id)
                .Select(g =>
                {
                    var book = g.First().Book!;
                    return new PostBookDto(
                        ToRef(book), book.FirstPublishYear, OpenLibraryUrl(book), g.Count(),
                        // Each mention counts as one vote plus the comment's upvotes.
                        g.Sum(r => 1 + Math.Max(r.Score, 0)),
                        g.Max(r => r.Confidence),
                        g.OrderByDescending(r => r.Score)
                            .Select(r => new MentionDto(r.CommentId, r.Author, r.Score, r.Body, r.MentionText, r.Confidence, r.Extractor))
                            .ToList());
                })
                .OrderByDescending(b => b.Votes)
                .ToList();

            return Results.Ok(new PostDetailDto(
                post.Id, post.Title, post.Author, post.Flair, post.SelfText, post.Score, post.NumComments, post.CreatedUtc,
                post.Permalink, post.Images.Where(i => i.DownloadError == null).Select(ToImage).ToList(), books,
                post.ExtractedAt, post.ExtractedWith, post.Over18));
        });

        // ?letter=A…Z (or # for titles that don't start with a letter) is the A–Z index on the books page.
        api.MapGet("/books", async (VibeShelfDb db, string? q, string? sort, string? letter, int? page, int? pageSize, bool? nsfw) =>
        {
            var shown = Shown(nsfw == true);
            var size = Math.Clamp(pageSize ?? 60, 1, 100);
            var p = Math.Max(page ?? 1, 1);
            var (query, ranked) = await VisibleBooks(db, q, nsfw == true);
            query = WithLetter(query, letter);
            if (ranked is not null && sort is null or "relevance")
            {
                var matching = (await query.Select(b => b.Id).ToListAsync()).ToHashSet();
                var pageIds = ranked.Where(matching.Contains).Skip((p - 1) * size).Take(size).ToList();
                return new PagedResult<BookSummaryDto>(await BookSummaries(db, pageIds, nsfw == true), matching.Count, p, size);
            }
            var ordered = sort switch
            {
                // Case-insensitive, with titles that don't start with a letter ("1984", "'Salem's Lot") after Z.
                "title" => query.OrderBy(b => EF.Functions.Glob(b.Title, "[A-Za-z]*") ? 0 : 1).ThenBy(b => EF.Functions.Collate(b.Title, "NOCASE")),
                "mentions" => query.OrderByDescending(b => b.Recommendations.AsQueryable().Count(shown)),
                _ => query.OrderByDescending(b => b.Recommendations.AsQueryable().Where(shown).Select(r => r.PostId).Distinct().Count())
                    .ThenByDescending(b => b.Recommendations.AsQueryable().Count(shown)),
            };
            // Ties broken by id, so the pages the app scrolls through never repeat or skip a book.
            query = ordered.ThenBy(b => b.Id);
            var total = await query.CountAsync();
            var ids = await query.Skip((p - 1) * size).Take(size).Select(b => b.Id).ToListAsync();
            return new PagedResult<BookSummaryDto>(await BookSummaries(db, ids, nsfw == true), total, p, size);
        });

        // How many books each letter of the A–Z index has: A…Z, then # for the rest; empty letters included.
        api.MapGet("/books/letters", async (VibeShelfDb db, string? q, bool? nsfw) =>
        {
            var (query, _) = await VisibleBooks(db, q, nsfw == true);
            var counts = (await query.Select(b => b.Title.Substring(0, 1).ToUpper()).ToListAsync())
                .GroupBy(first => first is [>= 'A' and <= 'Z'] ? first : "#")
                .ToDictionary(g => g.Key, g => g.Count());
            return Letters.Select(l => new CountDto(l, counts.GetValueOrDefault(l))).ToList();
        });

        // One query for the search page: matching vibes, the books recommended for them (searching
        // a mood finds books whose titles have nothing to do with it), and title/author matches.
        api.MapGet("/search", async (VibeShelfDb db, string? q, int? vibes, bool? nsfw) =>
        {
            var shown = Shown(nsfw == true);
            // "Show more" asks for a bigger list rather than a next page, so the order never shifts.
            var vibeLimit = Math.Clamp(vibes ?? 24, 1, 240);
            var query = (q ?? "").Trim();
            if (query.Length == 0) return new SearchResultDto("", [], 0, [], [], false, null);

            var hits = await SearchIndex.SearchPostsAsync(db, query, 500);
            var hitIds = hits.Select(h => h.Id).ToList();
            var scores = await VisiblePosts(db, nsfw == true).Where(p => hitIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Score }).ToDictionaryAsync(p => p.Id, p => p.Score);
            // bm25 is negative, lower is better. Upvotes nudge strong matches on loved posts up.
            var ranked = hits.Where(h => scores.ContainsKey(h.Id))
                .OrderByDescending(h => -h.Rank * (1 + Math.Log10(1 + Math.Max(scores[h.Id], 0)) / 4))
                .Select(h => h.Id).ToList();

            var bookHits = (await SearchIndex.SearchBooksAsync(db, query, 50)).Select(h => int.Parse(h.Id)).ToList();
            var shownBooks = await db.Books.Where(b => bookHits.Contains(b.Id) && b.Recommendations.AsQueryable().Any(shown))
                .Select(b => b.Id).ToListAsync();
            var books = await BookSummaries(db, bookHits.Where(shownBooks.Contains).Take(8).ToList(), nsfw == true);

            // "Between Two Fires" names a book: books that feel like it are the ones readers recommended
            // alongside it. "rainy" names a mood: books recommended for the vibes that match it.
            var normalized = TextNormalizer.NormalizeTitle(query);
            var named = normalized.Length >= 3
                ? books.FirstOrDefault(b => TextNormalizer.NormalizeTitle(TextNormalizer.MainTitle(b.Title)) == normalized)
                : null;
            var authorNamed = normalized.Length >= 3 && books.Any(b => TextNormalizer.NormalizeAuthor(b.Author) == normalized);
            var moodBooks = named is not null
                ? await BooksForVibes(db, await db.Recommendations.Where(r => r.BookId == named.Id).Where(shown)
                    .Select(r => r.PostId).Distinct().ToListAsync(), take: 12, nsfw == true, exclude: named.Id)
                : await BooksForVibes(db, ranked.Take(200).ToList(), take: 12, nsfw == true);

            return new SearchResultDto(query, await PostSummaries(db, ranked.Take(vibeLimit).ToList()), ranked.Count, moodBooks, books,
                BooksFirst: named is not null || authorNamed,
                SimilarTo: named is null ? null : new BookRefDto(named.Id, named.Title, named.Author, named.CoverUrl));
        });

        // The moodboard tiles these endlessly, so a random sample is plenty and keeps the payload small.
        api.MapGet("/moodboard", async (VibeShelfDb db, int? count, bool? nsfw) =>
            (await db.PostImages
                .Where(i => i.LocalFile != null && (nsfw == true || !i.Post!.Over18))
                .OrderBy(_ => EF.Functions.Random())
                .Take(Math.Clamp(count ?? 1500, 50, 3000))
                .Select(i => new { i.PostId, i.Post!.Title, i.LocalFile, i.Width, i.Height })
                .ToListAsync())
            .Select(i => new MoodboardImageDto(i.PostId, i.Title, Media("thumbs", DataPaths.ThumbFile(i.LocalFile!)), Media("images", i.LocalFile!),
                i.Width ?? 800, i.Height ?? 1000))
            .ToList());

        // Mood words that find something, with how many vibes each matches, for the search page.
        api.MapGet("/search/moods", async (VibeShelfDb db, IMemoryCache cache, bool? nsfw) =>
            await cache.GetOrCreateAsync(nsfw == true ? "moods-nsfw" : "moods", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
                var visible = (await VisiblePosts(db, nsfw == true).Select(p => p.Id).ToListAsync()).ToHashSet();
                var moods = new List<MoodDto>();
                var seen = new HashSet<string>();
                foreach (var term in MoodTerms)
                {
                    var ids = (await SearchIndex.SearchPostsAsync(db, term, 10_000, allWords: true))
                        .Select(h => h.Id).Where(visible.Contains).Order().ToList();
                    // "witchy" and "witches" stem alike and find the same vibes; suggest only the first.
                    if (ids.Count >= 3 && seen.Add(string.Join(',', ids))) moods.Add(new MoodDto(term, ids.Count));
                }
                return moods.OrderByDescending(m => m.Count).Take(30).ToList();
            }));

        api.MapGet("/books/{id:int}", async (VibeShelfDb db, int id, bool? nsfw) =>
        {
            var book = await db.Books.FirstOrDefaultAsync(b => b.Id == id);
            if (book is null) return Results.NotFound();
            var recs = await db.Recommendations.Where(r => r.BookId == id).Where(Shown(nsfw == true))
                .Select(r => new { r.PostId, r.CommentId, r.Comment!.Author, r.Comment.Score, r.Comment.Body, r.MentionText, r.Confidence, r.Extractor })
                .ToListAsync();
            var postIds = recs.Select(r => r.PostId).Distinct().ToList();
            var summaries = (await PostSummaries(db, postIds)).ToDictionary(s => s.Id);
            var posts = recs.GroupBy(r => r.PostId)
                .Where(g => summaries.ContainsKey(g.Key))
                .Select(g => new BookPostDto(summaries[g.Key], g.OrderByDescending(r => r.Score)
                    .Select(r => new MentionDto(r.CommentId, r.Author, r.Score, r.Body, r.MentionText, r.Confidence, r.Extractor)).ToList()))
                .OrderByDescending(p => p.Post.Score)
                .ToList();
            return Results.Ok(new BookDetailDto(book.Id, book.Title, book.Author, CoverUrl(book), book.FirstPublishYear,
                OpenLibraryUrl(book), posts.Sum(p => p.Mentions.Count), posts));
        });
    }

    /// <summary>Posts that have at least one image we could download; NSFW ones only when asked for (?nsfw=true).</summary>
    private static IQueryable<Post> VisiblePosts(VibeShelfDb db, bool nsfw) =>
        db.Posts.Where(p => (nsfw || !p.Over18) && p.Images.Any(i => i.LocalFile != null));

    /// <summary>Books recommended under a visible post, narrowed to title/author matches for <paramref name="q"/> (returned in rank order).</summary>
    private static async Task<(IQueryable<Book> Query, List<int>? Ranked)> VisibleBooks(VibeShelfDb db, string? q, bool nsfw)
    {
        var shown = Shown(nsfw);
        var query = db.Books.Where(b => b.Recommendations.AsQueryable().Any(shown));
        if (string.IsNullOrWhiteSpace(q)) return (query, null);
        var ranked = (await SearchIndex.SearchBooksAsync(db, q, 2000)).Select(h => int.Parse(h.Id)).ToList();
        return (query.Where(b => ranked.Contains(b.Id)), ranked);
    }

    private static readonly string[] Letters = [.. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), "#"];

    /// <summary>Books whose title starts with <paramref name="letter"/>, either case; "#" for titles that don't start with A–Z.</summary>
    private static IQueryable<Book> WithLetter(IQueryable<Book> query, string? letter) => letter?.ToUpperInvariant() switch
    {
        "#" => query.Where(b => !EF.Functions.Glob(b.Title, "[A-Za-z]*")),
        [>= 'A' and <= 'Z'] and var l => query.Where(b => EF.Functions.Glob(b.Title, $"[{l}{l.ToLowerInvariant()}]*")),
        _ => query,
    };

    /// <summary>
    /// Recommendations made under a visible post. Book counts only include these, so a book page
    /// never claims more vibes or mentions than it shows (e.g. posts whose images were deleted on Reddit).
    /// </summary>
    /// <remarks>Assign to a local before use: EF can translate a captured expression, not a method call inside a query.</remarks>
    private static Expression<Func<Recommendation, bool>> Shown(bool nsfw) => nsfw ? ShownAll : ShownSafe;

    private static readonly Expression<Func<Recommendation, bool>> ShownSafe =
        r => !r.Post!.Over18 && r.Post.Images.Any(i => i.LocalFile != null);

    private static readonly Expression<Func<Recommendation, bool>> ShownAll =
        r => r.Post!.Images.Any(i => i.LocalFile != null);

    private const int MaxCardImages = 8;

    /// <summary>Candidate mood words for search suggestions; only those that match a few vibes are shown.</summary>
    private static readonly string[] MoodTerms =
    [
        "cozy", "rainy", "autumn", "winter", "summer", "spring", "snow", "ocean", "beach", "island", "lighthouse",
        "forest", "woods", "mountains", "desert", "jungle", "garden", "cabin", "small town", "village", "city",
        "night", "dark academia", "gothic", "witchy", "cottagecore", "whimsical", "eerie", "creepy", "spooky",
        "haunted", "liminal", "melancholy", "dreamy", "nostalgic", "magical", "fairy", "folk horror", "folklore",
        "mythology", "victorian", "medieval", "space", "cyberpunk", "post-apocalyptic", "romance", "cafe",
        "bookstore", "library", "road trip", "summer camp", "boarding school", "surreal", "cosmic horror",
        "pirates", "dragons", "vampires", "ghosts", "witches", "christmas", "halloween", "tropical", "royal",
        "wilderness", "found family", "hopeful", "lonely", "chaotic", "peaceful",
    ];

    /// <summary>Books recommended for the given vibes, most matching vibes first.</summary>
    private static async Task<List<MoodBookDto>> BooksForVibes(VibeShelfDb db, List<string> postIds, int take, bool nsfw, int? exclude = null)
    {
        if (postIds.Count == 0) return [];
        var counts = (await db.Recommendations.Where(r => postIds.Contains(r.PostId) && r.BookId != exclude)
                .Select(r => new { r.BookId, r.PostId }).ToListAsync())
            .GroupBy(r => r.BookId)
            .Select(g => new { BookId = g.Key, Vibes = g.Select(r => r.PostId).Distinct().Count(), Mentions = g.Count() })
            // With plenty of matching vibes, one stray recommendation isn't a mood match.
            .Where(b => postIds.Count < 5 || b.Vibes >= 2)
            .OrderByDescending(b => b.Vibes).ThenByDescending(b => b.Mentions)
            .Take(take)
            .ToList();
        var summaries = (await BookSummaries(db, counts.Select(c => c.BookId).ToList(), nsfw)).ToDictionary(b => b.Id);
        return counts.Where(c => summaries.ContainsKey(c.BookId)).Select(c => new MoodBookDto(summaries[c.BookId], c.Vibes)).ToList();
    }

    /// <summary>Book cards in the order of <paramref name="ids"/>, with counts and vibe thumbnails.</summary>
    private static async Task<List<BookSummaryDto>> BookSummaries(VibeShelfDb db, List<int> ids, bool nsfw)
    {
        var shown = Shown(nsfw);
        var rows = await db.Books.Where(b => ids.Contains(b.Id))
            .Select(b => new
            {
                Book = b,
                PostCount = b.Recommendations.AsQueryable().Where(shown).Select(r => r.PostId).Distinct().Count(),
                MentionCount = b.Recommendations.AsQueryable().Count(shown),
            })
            .ToDictionaryAsync(r => r.Book.Id);

        // First image of each post the book was recommended for.
        var vibeImages = (await db.Recommendations.Where(r => ids.Contains(r.BookId)).Where(shown)
                .Select(r => new
                {
                    r.BookId,
                    File = r.Post!.Images.Where(i => i.LocalFile != null).OrderBy(i => i.Position).Select(i => i.LocalFile).FirstOrDefault(),
                })
                .ToListAsync())
            .Where(x => x.File != null)
            .GroupBy(x => x.BookId)
            .ToDictionary(g => g.Key, g => g.Select(x => Media("images", x.File!)).Distinct().Take(4).ToList());

        return ids.Where(rows.ContainsKey).Select(id =>
        {
            var r = rows[id];
            return new BookSummaryDto(r.Book.Id, r.Book.Title, r.Book.Author, CoverUrl(r.Book), r.Book.FirstPublishYear,
                r.PostCount, r.MentionCount, vibeImages.GetValueOrDefault(id) ?? []);
        }).ToList();
    }

    private static async Task<List<PostSummaryDto>> PostSummaries(VibeShelfDb db, List<string> ids)
    {
        var rows = await db.Posts.Where(p => ids.Contains(p.Id))
            .Select(p => new
            {
                Post = p,
                // The cards cycle through the first few images; more than this is rarely looked at.
                Images = p.Images.Where(i => i.LocalFile != null).OrderBy(i => i.Position).Take(MaxCardImages).ToList(),
                ImageCount = p.Images.Count(i => i.LocalFile != null),
                BookCount = p.Recommendations.Select(r => r.BookId).Distinct().Count(),
            })
            .ToListAsync();

        var recs = await db.Recommendations.Where(r => ids.Contains(r.PostId))
            .Select(r => new { r.PostId, r.Book, CommentScore = r.Comment!.Score })
            .ToListAsync();
        var topBooks = recs.GroupBy(r => r.PostId).ToDictionary(g => g.Key, g => g
            .GroupBy(r => r.Book!.Id)
            .OrderByDescending(b => b.Sum(r => 1 + Math.Max(r.CommentScore, 0)))
            .Take(4)
            .Select(b => ToRef(b.First().Book!))
            .ToList());

        var byId = rows.Where(r => r.Images.Count > 0).ToDictionary(r => r.Post.Id);
        return ids.Where(byId.ContainsKey).Select(id =>
        {
            var r = byId[id];
            return new PostSummaryDto(r.Post.Id, r.Post.Title, r.Post.Flair, r.Post.Score, r.Post.NumComments, r.Post.CreatedUtc,
                ToImage(r.Images[0]), r.Images.Select(ToImage).ToList(), r.ImageCount, r.BookCount, topBooks.GetValueOrDefault(id) ?? [], r.Post.Over18);
        }).ToList();
    }

    private static async Task<LlmStatsDto> LlmStatsAsync(VibeShelfDb db)
    {
        var calls = await db.LlmUsage.ToListAsync();
        var months = calls.GroupBy(c => c.CreatedAt.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => new LlmMonthDto(g.Key, g.Sum(c => (long)c.InputTokens + c.OutputTokens), g.Sum(c => c.CostUsd ?? 0)));
        return new LlmStatsDto(
            calls.Count,
            calls.Select(c => c.PostId).Distinct().Count(),
            calls.Sum(c => (long)c.InputTokens),
            calls.Sum(c => (long)c.CachedInputTokens),
            calls.Sum(c => (long)c.OutputTokens),
            calls.Sum(c => c.CostUsd ?? 0),
            calls.Count(c => c.CostUsd is null),
            calls.Count > 0 ? calls.Min(c => c.CreatedAt) : null,
            calls.Select(c => c.Model).Distinct().Order().ToList(),
            MonthRange(months.Keys).Select(m => months.GetValueOrDefault(m) ?? new LlmMonthDto(m, 0, 0)).ToList(),
            LlmPricing.InputPerMillion, LlmPricing.CachedInputPerMillion, LlmPricing.OutputPerMillion);
    }

    /// <summary>Every month from the first to the last of <paramref name="months"/> ("yyyy-MM"), so quiet months show as gaps.</summary>
    private static IEnumerable<string> MonthRange(IEnumerable<string> months)
    {
        var sorted = months.Order().ToList();
        if (sorted.Count == 0) yield break;
        var first = DateTime.ParseExact(sorted[0], "yyyy-MM", CultureInfo.InvariantCulture);
        var last = DateTime.ParseExact(sorted[^1], "yyyy-MM", CultureInfo.InvariantCulture);
        for (var m = first; m <= last; m = m.AddMonths(1)) yield return m.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    private static ImageDto ToImage(PostImage i) =>
        new(i.LocalFile is not null ? Media("images", i.LocalFile) : i.SourceUrl, i.Width, i.Height, i.Caption);

    private static BookRefDto ToRef(Book b) => new(b.Id, b.Title, b.Author, CoverUrl(b));

    private static string Media(string folder, string file) => $"{_mediaBase}/{folder}/{file}";

    /// <summary>Our copy of the cover once the pipeline has cached it, otherwise Open Library's.</summary>
    private static string? CoverUrl(Book b) => b.CoverId switch
    {
        null => null,
        { } id when b.CoverCachedAt is not null => Media("covers", DataPaths.CoverFile(id)),
        { } id => $"https://covers.openlibrary.org/b/id/{id}-M.jpg",
    };

    private static string? OpenLibraryUrl(Book b) => b.OpenLibraryKey is null ? null : $"https://openlibrary.org{b.OpenLibraryKey}";
}
