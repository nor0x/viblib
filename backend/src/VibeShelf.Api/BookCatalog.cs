using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VibeShelf.Core.Data;

namespace VibeShelf.Api;

/// <summary>A visible book: what the books page sorts and filters on, and its card's counts and vibe images.</summary>
/// <param name="VibeImages">Local file of the first image of up to four vibes the book was recommended for.</param>
public record CatalogBook(int Id, string Title, int PostCount, int MentionCount, IReadOnlyList<string> VibeImages);

/// <summary>Every visible book in each order the books page offers.</summary>
public sealed class Catalog(IReadOnlyList<CatalogBook> popular, IReadOnlyList<CatalogBook> mentions, IReadOnlyList<CatalogBook> title)
{
    public IReadOnlyDictionary<int, CatalogBook> ById { get; } = popular.ToDictionary(b => b.Id);

    /// <summary>All visible books for ?sort=popular (the default), mentions or title.</summary>
    public IReadOnlyList<CatalogBook> Ordered(string? sort) => sort switch
    {
        "title" => title,
        "mentions" => mentions,
        _ => popular,
    };
}

/// <summary>
/// The books page sorts all 45,000+ books by how many vibes and mentions they have. Counting that
/// in SQL for every request took 10 s and more on the host, so it is counted once and kept here.
/// </summary>
/// <remarks>
/// The database only changes while the site is offline for an upload, which restarts the app, so
/// the catalog doesn't go stale in production. It expires anyway, for an API run next to a local ingest.
/// </remarks>
public sealed class BookCatalog(IServiceScopeFactory scopes, IMemoryCache cache)
{
    private const string Key = "book-catalog";
    private const int MaxVibeImages = 4;

    /// <summary>The catalog of books shown with (<paramref name="nsfw"/>) or without NSFW vibes.</summary>
    public async Task<Catalog> Get(bool nsfw)
    {
        var (safe, all) = await cache.GetOrCreate(Key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
            // The task, not its result, is cached, so requests that come in while it loads wait for
            // the one load. Task.Run: Microsoft.Data.Sqlite's async methods run synchronously.
            var load = Task.Run(Load);
            // A failed load isn't kept: the next request tries again.
            load.ContinueWith(_ => cache.Remove(Key), TaskContinuationOptions.OnlyOnFaulted);
            return load;
        })!;
        return nsfw ? all : safe;
    }

    private async Task<(Catalog Safe, Catalog All)> Load()
    {
        // Its own scope: the catalog is shared, and outlives the request that happens to load it.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VibeShelfDb>();

        var over18 = await Endpoints.VisiblePosts(db, nsfw: true).ToDictionaryAsync(p => p.Id, p => p.Over18);
        var firstImages = (await db.PostImages.Where(i => i.LocalFile != null)
                .Select(i => new { i.PostId, i.Position, i.LocalFile }).ToListAsync())
            .GroupBy(i => i.PostId)
            .ToDictionary(g => g.Key, g => g.MinBy(i => i.Position)!.LocalFile!);
        // Only these columns: SQLite reads them from the (PostId, BookId, CommentId) index alone.
        // Fetching recommendation rows by book instead (as SQL counting per book does) is what was slow.
        var recs = (await db.Recommendations.Select(r => new { r.Id, r.PostId, r.BookId }).ToListAsync())
            .Where(r => over18.ContainsKey(r.PostId))
            .ToList();
        var titles = await db.Books.Select(b => new { b.Id, b.Title }).ToDictionaryAsync(b => b.Id, b => b.Title);

        Catalog Build(IEnumerable<(int Id, string PostId, int BookId)> shown)
        {
            var books = shown.GroupBy(r => r.BookId).Select(g =>
            {
                // The vibes it was first recommended for come first.
                var posts = g.OrderBy(r => r.Id).Select(r => r.PostId).Distinct().ToList();
                return new CatalogBook(g.Key, titles[g.Key], posts.Count, g.Count(),
                    [.. posts.Take(MaxVibeImages).Select(p => firstImages[p])]);
            }).ToList();
            // Ties broken by id, so the pages the app scrolls through never repeat or skip a book.
            return new Catalog(
                [.. books.OrderByDescending(b => b.PostCount).ThenByDescending(b => b.MentionCount).ThenBy(b => b.Id)],
                [.. books.OrderByDescending(b => b.MentionCount).ThenBy(b => b.Id)],
                // Case-insensitive, with titles that don't start with a letter ("1984", "'Salem's Lot") after Z.
                [.. books.OrderBy(b => LetterOf(b.Title) == "#").ThenBy(b => b.Title, NoCase).ThenBy(b => b.Id)]);
        }

        return (
            Build(recs.Where(r => !over18[r.PostId]).Select(r => (r.Id, r.PostId, r.BookId))),
            Build(recs.Select(r => (r.Id, r.PostId, r.BookId))));
    }

    /// <summary>The A–Z index letter a title is listed under: A…Z, or # when it doesn't start with a letter.</summary>
    public static string LetterOf(string title) =>
        title is [var c, ..] && char.IsAsciiLetter(c) ? char.ToUpperInvariant(c).ToString() : "#";

    /// <summary>Like SQLite's NOCASE collation: only A–Z fold to a–z.</summary>
    private static readonly Comparer<string> NoCase = Comparer<string>.Create((a, b) =>
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var diff = Fold(a[i]) - Fold(b[i]);
            if (diff != 0) return diff;
        }
        return a.Length - b.Length;

        static char Fold(char c) => char.IsAsciiLetterUpper(c) ? (char)(c + 32) : c;
    });
}
