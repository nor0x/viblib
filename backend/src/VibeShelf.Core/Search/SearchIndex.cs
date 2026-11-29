using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Search;

public record SearchHit(string Id, double Rank);

/// <summary>
/// Full-text search over vibes (post title, genre flair, description, image captions) and books
/// (title, author), using SQLite FTS5 with Porter stemming. Comments are deliberately left out:
/// "rain" appears in the comments of eight times as many posts as it describes, and a book named
/// in comments ("Piranesi") belongs in the book results, not the vibe results. Books still reach
/// mood searches through the posts they were recommended for.
/// </summary>
public static partial class SearchIndex
{
    // Both tables are contentless (content=''): only the index is stored, the text stays in
    // Posts/Books. Rows are keyed by rowid: Posts' implicit rowid and Books.Id.
    public const string CreateSql = """
        CREATE VIRTUAL TABLE IF NOT EXISTS "PostSearch" USING fts5(
            title, flair, body, content='', tokenize='porter unicode61 remove_diacritics 2');
        CREATE VIRTUAL TABLE IF NOT EXISTS "BookSearch" USING fts5(
            title, author, content='', tokenize='porter unicode61 remove_diacritics 2');
        """;

    public const string RebuildSql = """
        INSERT INTO "PostSearch"("PostSearch") VALUES('delete-all');
        INSERT INTO "PostSearch"(rowid, title, flair, body)
        SELECT p.rowid, p."Title", coalesce(p."Flair", ''),
               coalesce(p."SelfText", '') || ' ' || coalesce(
                   (SELECT group_concat(i."Caption", ' ') FROM "PostImages" i WHERE i."PostId" = p."Id" AND i."Caption" IS NOT NULL), '')
        FROM "Posts" p;
        INSERT INTO "BookSearch"("BookSearch") VALUES('delete-all');
        INSERT INTO "BookSearch"(rowid, title, author)
        SELECT b."Id", b."Title", coalesce(b."Author", '')
        FROM "Books" b
        WHERE EXISTS (SELECT 1 FROM "Recommendations" r WHERE r."BookId" = b."Id");
        """;

    /// <summary>Rebuilds both indexes from scratch; about two seconds for a few thousand posts.</summary>
    public static async Task RebuildAsync(VibeShelfDb db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync(CreateSql, ct);
        await db.Database.ExecuteSqlRawAsync(RebuildSql, ct);
    }

    /// <summary>
    /// Vibes matching <paramref name="query"/>, best first (bm25: title outweighs flair outweighs
    /// description). Unless <paramref name="allWords"/>, a query whose words together find almost
    /// nothing falls back to vibes matching any of them.
    /// </summary>
    public static Task<List<SearchHit>> SearchPostsAsync(VibeShelfDb db, string query, int limit, bool allWords = false, CancellationToken ct = default) =>
        SearchAsync(query, fallbackToAnyWord: !allWords, match => db.Database.SqlQuery<SearchHit>($"""
            SELECT p."Id" AS "Id", bm25("PostSearch", 10.0, 4.0, 3.0) AS "Rank"
            FROM "PostSearch" s JOIN "Posts" p ON p.rowid = s.rowid
            WHERE "PostSearch" MATCH {match}
            ORDER BY "Rank" LIMIT {limit}
            """).ToListAsync(ct));

    /// <summary>
    /// Books whose title or author contains every word of <paramref name="query"/>, best first. No
    /// any-word fallback here: for "dark academia" that would list every book with "Dark" in its title.
    /// </summary>
    public static Task<List<SearchHit>> SearchBooksAsync(VibeShelfDb db, string query, int limit, CancellationToken ct = default) =>
        SearchAsync(query, fallbackToAnyWord: false, match => db.Database.SqlQuery<SearchHit>($"""
            SELECT CAST(s.rowid AS TEXT) AS "Id", bm25("BookSearch", 5.0, 2.0) AS "Rank"
            FROM "BookSearch" s
            WHERE "BookSearch" MATCH {match}
            ORDER BY "Rank" LIMIT {limit}
            """).ToListAsync(ct));

    /// <summary>All words first; optionally, if that finds almost nothing, any of the words.</summary>
    private static async Task<List<SearchHit>> SearchAsync(string query, bool fallbackToAnyWord, Func<string, Task<List<SearchHit>>> run)
    {
        if (ToMatchQuery(query, matchAll: true) is not { } all) return [];
        var hits = await run(all);
        if (fallbackToAnyWord && hits.Count < 3 && ToMatchQuery(query, matchAll: false) is { } any && any != all)
        {
            var seen = hits.Select(h => h.Id).ToHashSet();
            hits.AddRange((await run(any)).Where(h => seen.Add(h.Id)));
        }
        return hits;
    }

    /// <summary>
    /// Turns free text into a safe FTS5 query: words only (no FTS syntax from the user), filler
    /// like "books that feel like" dropped, prefix matching so "autum" finds "autumn", and
    /// adjectives in -y also matching their noun ("rainy" → rain*, "spooky" → spook*), which
    /// Porter stemming alone keeps apart.
    /// </summary>
    public static string? ToMatchQuery(string input, bool matchAll = true)
    {
        var words = Word().Matches(input.ToLowerInvariant())
            .Select(m => m.Value.Replace("'", ""))
            .Where(w => w.Length > 0 && !FillerWords.Contains(w))
            .Distinct()
            .Take(8)
            .ToList();
        if (words.Count == 0) return null;

        var terms = words.Select(w =>
        {
            var term = w.Length >= 3 ? $"\"{w}\"*" : $"\"{w}\"";
            return w.Length > 4 && w.EndsWith('y') ? $"({term} OR \"{w[..^1]}\"*)" : term;
        });
        return string.Join(matchAll ? " AND " : " OR ", terms);
    }

    private static readonly HashSet<string> FillerWords =
    [
        "a", "an", "the", "and", "or", "of", "to", "in", "on", "at", "for", "with", "that", "this", "these",
        "book", "books", "novel", "novels", "read", "reads", "like", "feel", "feels", "feeling", "vibe",
        "vibes", "something", "anything", "any", "some", "looking", "recommendation", "recommendations",
    ];

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:'[\p{L}]+)?")]
    private static partial Regex Word();
}
