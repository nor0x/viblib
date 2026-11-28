using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

public record ResolvedBook(
    string Title,
    string? Author,
    string? OpenLibraryKey,
    long? CoverId,
    int? FirstPublishYear,
    double Confidence);

/// <summary>Open Library search results keyed by normalized query, persisted in <see cref="BookLookup"/>.</summary>
public class BookLookupCache
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<OpenLibraryWork>> _entries = new();
    private readonly ConcurrentDictionary<string, byte> _dirty = new();
    private readonly ConcurrentDictionary<string, byte> _authors = new();

    /// <summary>
    /// True for normalized names of authors seen in any catalog result. A bare "Stephen King" in a
    /// comment recommends the author, not Harold Bloom's book titled "Stephen King".
    /// </summary>
    public bool IsKnownAuthor(string name) => _authors.ContainsKey(TextNormalizer.NormalizeAuthor(name));

    private void AddAuthors(IEnumerable<OpenLibraryWork> works)
    {
        foreach (var a in works.SelectMany(w => w.Authors)) _authors.TryAdd(TextNormalizer.NormalizeAuthor(a), 0);
    }

    public static async Task<BookLookupCache> LoadAsync(VibeShelfDb db, CancellationToken ct)
    {
        var cache = new BookLookupCache();
        await foreach (var row in db.BookLookups.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct))
        {
            var works = row.ResultJson is null ? [] : JsonSerializer.Deserialize<List<OpenLibraryWork>>(row.ResultJson) ?? [];
            cache._entries[row.Key] = works;
            cache.AddAuthors(works);
        }
        return cache;
    }

    public bool TryGet(string key, out IReadOnlyList<OpenLibraryWork> works) => _entries.TryGetValue(key, out works!);

    public void Set(string key, IReadOnlyList<OpenLibraryWork> works)
    {
        _entries[key] = works;
        AddAuthors(works);
        _dirty[key] = 0;
    }

    public async Task FlushAsync(VibeShelfDb db, CancellationToken ct)
    {
        var keys = _dirty.Keys.ToList();
        if (keys.Count == 0) return;
        var existing = await db.BookLookups.Where(l => keys.Contains(l.Key)).ToDictionaryAsync(l => l.Key, ct);
        foreach (var key in keys)
        {
            var json = JsonSerializer.Serialize(_entries[key]);
            if (existing.TryGetValue(key, out var row))
            {
                row.ResultJson = json;
                row.LookedUpAt = DateTimeOffset.UtcNow;
            }
            else
            {
                db.BookLookups.Add(new BookLookup { Key = key, ResultJson = json, LookedUpAt = DateTimeOffset.UtcNow });
            }
            _dirty.TryRemove(key, out _);
        }
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Turns raw candidates into catalog books. Weaker evidence (a bare short line) needs a closer
/// and more popular Open Library match than strong evidence ("Title by Author").
/// </summary>
public class BookResolver(OpenLibraryClient openLibrary, BookLookupCache cache, int maxConcurrency = 3)
{
    private readonly SemaphoreSlim _throttle = new(maxConcurrency);

    public async Task<ResolvedBook?> ResolveAsync(BookCandidate c, CancellationToken ct)
    {
        switch (c.Kind)
        {
            case MentionKind.Llm:
            {
                var works = await SearchAsync(c.Title, c.Author, ct);
                var match = Best(c, works, minTitle: 0.75, requireAuthor: c.Author is not null, minReadingLog: 0);
                if (match is null && c.Author is not null)
                    match = Best(c, await SearchAsync(c.Title, null, ct), minTitle: 0.9, requireAuthor: true, minReadingLog: 0);
                // The model is trusted on its own; the catalog only adds covers and canonical names.
                return match is null
                    ? new ResolvedBook(c.Title, c.Author, null, null, null, 0.85)
                    : FromWork(match, 0.95);
            }
            case MentionKind.TitleByAuthor:
            {
                var match = Best(c, await SearchAsync(c.Title, c.Author, ct), minTitle: 0.8, requireAuthor: true, minReadingLog: 0)
                            ?? Best(c, await SearchAsync(c.Title, null, ct), minTitle: 0.9, requireAuthor: true, minReadingLog: 0);
                return match is null ? null : FromWork(match, 0.9);
            }
            case MentionKind.Emphasized or MentionKind.Quoted:
            {
                var match = Best(c, await SearchAsync(c.Title, null, ct), minTitle: 0.9, requireAuthor: false, minReadingLog: 15);
                return match is null ? null : FromWork(match, 0.75);
            }
            case MentionKind.ShortLine or MentionKind.TitleCaseRun when TextNormalizer.WordCount(c.Title) >= 2 && cache.IsKnownAuthor(c.Title):
                return null;
            case MentionKind.ShortLine:
            {
                var match = Best(c, await SearchAsync(c.Title, null, ct), minTitle: 0.92, requireAuthor: false, minReadingLog: 25);
                return match is null ? null : FromWork(match, 0.65);
            }
            case MentionKind.TitleCaseRun:
            {
                // Two-word runs are often places or names ("New Orleans"); ask for a well-known book.
                var minReadingLog = TextNormalizer.WordCount(c.Title) <= 2 ? 150 : 50;
                var match = Best(c, await SearchAsync(c.Title, null, ct), minTitle: 0.95, requireAuthor: false, minReadingLog);
                return match is null ? null : FromWork(match, 0.55);
            }
            default:
                return null;
        }
    }

    internal static OpenLibraryWork? Best(BookCandidate c, IReadOnlyList<OpenLibraryWork> works, double minTitle, bool requireAuthor, int minReadingLog)
    {
        var scored = works
            .Select(w => (Work: w, Sim: TextNormalizer.TitleSimilarity(c.Title, w.Title)))
            .Where(x => x.Sim >= minTitle)
            .Where(x => !requireAuthor || TextNormalizer.AuthorMatches(c.Author, x.Work.Authors))
            .Where(x => x.Work.ReadingLogCount >= minReadingLog || x.Work.EditionCount * 10 >= minReadingLog && minReadingLog > 0)
            .ToList();
        if (scored.Count == 0) return null;
        // Among near-equal title matches, the most-read work is almost always the one meant
        // ("Rebecca" → du Maurier, not a 2009 picture book).
        var top = scored.Max(x => x.Sim);
        // Similarity ignores articles, so "The Secret History" also matches "A Secret History";
        // a different article written by the reader is a strong signal it's the other book.
        var article = TextNormalizer.LeadingArticleOf(c.Title);
        return scored.Where(x => x.Sim >= top - 0.05)
            .OrderBy(x => article != "" && TextNormalizer.LeadingArticleOf(x.Work.Title) is { Length: > 0 } a && a != article)
            .ThenByDescending(x => x.Work.ReadingLogCount + 5 * x.Work.EditionCount)
            .First().Work;
    }

    private async Task<IReadOnlyList<OpenLibraryWork>> SearchAsync(string title, string? author, CancellationToken ct)
    {
        var key = $"{TextNormalizer.NormalizeKeepingArticle(title)}|{TextNormalizer.NormalizeAuthor(author)}";
        if (cache.TryGet(key, out var cached)) return cached;
        await _throttle.WaitAsync(ct);
        try
        {
            if (cache.TryGet(key, out cached)) return cached;
            var works = await openLibrary.SearchAsync(title, author, ct);
            cache.Set(key, works);
            return works;
        }
        finally
        {
            _throttle.Release();
        }
    }

    private static ResolvedBook FromWork(OpenLibraryWork w, double confidence) =>
        new(TextNormalizer.DisplayTitle(w.Title), w.Authors.FirstOrDefault(), w.Key, w.CoverId, w.FirstPublishYear, confidence);
}
