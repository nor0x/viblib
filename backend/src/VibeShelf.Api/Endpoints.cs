using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VibeShelf.Core;
using VibeShelf.Core.Data;

namespace VibeShelf.Api;

public record ImageDto(string Url, int? Width, int? Height, string? Caption);
public record BookRefDto(int Id, string Title, string? Author, string? CoverUrl);
public record PostSummaryDto(
    string Id, string Title, string? Flair, int Score, int NumComments, DateTimeOffset CreatedUtc,
    ImageDto Cover, IReadOnlyList<ImageDto> Images, int ImageCount, int BookCount, IReadOnlyList<BookRefDto> TopBooks);
public record MentionDto(string CommentId, string? Author, int Score, string Body, string MentionText, double Confidence, string Extractor);
public record PostBookDto(BookRefDto Book, int? FirstPublishYear, string? OpenLibraryUrl, int Mentions, int Votes, double Confidence, IReadOnlyList<MentionDto> Comments);
public record PostDetailDto(
    string Id, string Title, string? Author, string? Flair, string? SelfText, int Score, int NumComments,
    DateTimeOffset CreatedUtc, string Permalink, IReadOnlyList<ImageDto> Images, IReadOnlyList<PostBookDto> Books,
    DateTimeOffset? ExtractedAt, string? ExtractedWith);
public record BookSummaryDto(int Id, string Title, string? Author, string? CoverUrl, int? FirstPublishYear, int PostCount, int MentionCount, IReadOnlyList<string> VibeImages);
public record BookPostDto(PostSummaryDto Post, IReadOnlyList<MentionDto> Mentions);
public record BookDetailDto(int Id, string Title, string? Author, string? CoverUrl, int? FirstPublishYear, string? OpenLibraryUrl, int MentionCount, IReadOnlyList<BookPostDto> Posts);
public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
public record FlairDto(string Name, int Count);
public record StatsDto(int Posts, int Images, int Comments, int Books, int Recommendations, DateTimeOffset? LastIngestedAt);

public static class Endpoints
{
    private static DataPaths _paths = null!;

    public static void MapVibeShelfApi(this WebApplication app, DataPaths paths)
    {
        _paths = paths;
        var api = app.MapGroup("/api");

        api.MapGet("/stats", async (VibeShelfDb db) => new StatsDto(
            await VisiblePosts(db).CountAsync(),
            await db.PostImages.CountAsync(i => i.LocalFile != null),
            await db.Comments.CountAsync(),
            await db.Books.CountAsync(b => b.Recommendations.AsQueryable().Any(Shown)),
            await db.Recommendations.CountAsync(),
            await db.Posts.MaxAsync(p => (DateTimeOffset?)p.IngestedAt)));

        api.MapGet("/flairs", async (VibeShelfDb db) =>
            (await VisiblePosts(db).Where(p => p.Flair != null && p.Flair != "None/Any")
                .GroupBy(p => p.Flair!)
                .Select(g => new FlairDto(g.Key, g.Count()))
                .ToListAsync())
            .OrderByDescending(f => f.Count).ToList());

        api.MapGet("/posts", async (VibeShelfDb db, string? q, string? flair, string? sort, int? page, int? pageSize) =>
        {
            var size = Math.Clamp(pageSize ?? 24, 1, 100);
            var p = Math.Max(page ?? 1, 1);
            var query = VisiblePosts(db);
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => EF.Functions.Like(x.Title, $"%{q.Trim()}%"));
            if (!string.IsNullOrWhiteSpace(flair)) query = query.Where(x => x.Flair == flair);
            query = sort switch
            {
                "new" => query.OrderByDescending(x => x.CreatedUtc),
                "books" => query.OrderByDescending(x => x.Recommendations.Select(r => r.BookId).Distinct().Count()).ThenByDescending(x => x.Score),
                "discussed" => query.OrderByDescending(x => x.NumComments),
                _ => query.OrderByDescending(x => x.Score),
            };
            var total = await query.CountAsync();
            var ids = await query.Skip((p - 1) * size).Take(size).Select(x => x.Id).ToListAsync();
            return new PagedResult<PostSummaryDto>(await PostSummaries(db, ids), total, p, size);
        });

        api.MapGet("/posts/random", async (VibeShelfDb db) =>
        {
            var id = await VisiblePosts(db).Where(p => p.Recommendations.Any())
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
                post.ExtractedAt, post.ExtractedWith));
        });

        api.MapGet("/books", async (VibeShelfDb db, string? q, string? sort, int? page, int? pageSize) =>
        {
            var size = Math.Clamp(pageSize ?? 30, 1, 100);
            var p = Math.Max(page ?? 1, 1);
            var query = db.Books.Where(b => b.Recommendations.AsQueryable().Any(Shown));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = $"%{q.Trim()}%";
                query = query.Where(b => EF.Functions.Like(b.Title, like) || EF.Functions.Like(b.Author!, like));
            }
            query = sort switch
            {
                "title" => query.OrderBy(b => b.Title),
                "mentions" => query.OrderByDescending(b => b.Recommendations.AsQueryable().Count(Shown)),
                _ => query.OrderByDescending(b => b.Recommendations.AsQueryable().Where(Shown).Select(r => r.PostId).Distinct().Count())
                    .ThenByDescending(b => b.Recommendations.AsQueryable().Count(Shown)),
            };
            var total = await query.CountAsync();
            var rows = await query.Skip((p - 1) * size).Take(size)
                .Select(b => new
                {
                    Book = b,
                    PostCount = b.Recommendations.AsQueryable().Where(Shown).Select(r => r.PostId).Distinct().Count(),
                    MentionCount = b.Recommendations.AsQueryable().Count(Shown),
                })
                .ToListAsync();

            // First image of each post the book was recommended for.
            var bookIds = rows.Select(r => r.Book.Id).ToList();
            var vibeImages = (await db.Recommendations.Where(r => bookIds.Contains(r.BookId)).Where(Shown)
                    .Select(r => new
                    {
                        r.BookId,
                        File = r.Post!.Images.Where(i => i.LocalFile != null).OrderBy(i => i.Position).Select(i => i.LocalFile).FirstOrDefault(),
                    })
                    .ToListAsync())
                .Where(x => x.File != null)
                .GroupBy(x => x.BookId)
                .ToDictionary(g => g.Key, g => g.Select(x => $"/images/{x.File}").Distinct().Take(4).ToList());

            return new PagedResult<BookSummaryDto>(rows.Select(r => new BookSummaryDto(
                r.Book.Id, r.Book.Title, r.Book.Author, CoverUrl(r.Book.CoverId), r.Book.FirstPublishYear, r.PostCount, r.MentionCount,
                vibeImages.GetValueOrDefault(r.Book.Id) ?? [])).ToList(), total, p, size);
        });

        api.MapGet("/books/{id:int}", async (VibeShelfDb db, int id) =>
        {
            var book = await db.Books.FirstOrDefaultAsync(b => b.Id == id);
            if (book is null) return Results.NotFound();
            var recs = await db.Recommendations.Where(r => r.BookId == id)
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
            return Results.Ok(new BookDetailDto(book.Id, book.Title, book.Author, CoverUrl(book.CoverId), book.FirstPublishYear,
                OpenLibraryUrl(book), posts.Sum(p => p.Mentions.Count), posts));
        });
    }

    /// <summary>Posts that have at least one image we could download.</summary>
    private static IQueryable<Post> VisiblePosts(VibeShelfDb db) =>
        db.Posts.Where(p => !p.Over18 && p.Images.Any(i => i.LocalFile != null));

    /// <summary>
    /// Recommendations made under a visible post. Book counts only include these, so a book page
    /// never claims more vibes or mentions than it shows (e.g. posts whose images were deleted on Reddit).
    /// </summary>
    private static readonly Expression<Func<Recommendation, bool>> Shown =
        r => !r.Post!.Over18 && r.Post.Images.Any(i => i.LocalFile != null);

    private const int MaxCardImages = 8;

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
                ToImage(r.Images[0]), r.Images.Select(ToImage).ToList(), r.ImageCount, r.BookCount, topBooks.GetValueOrDefault(id) ?? []);
        }).ToList();
    }

    private static ImageDto ToImage(PostImage i) =>
        new(i.LocalFile is not null ? $"/images/{i.LocalFile}" : i.SourceUrl, i.Width, i.Height, i.Caption);

    private static BookRefDto ToRef(Book b) => new(b.Id, b.Title, b.Author, CoverUrl(b.CoverId));

    /// <summary>Locally cached cover when the pipeline has fetched it, otherwise Open Library's.</summary>
    private static string? CoverUrl(long? coverId, string size = "M")
    {
        if (coverId is not { } id) return null;
        if (size == "M" && File.Exists(Path.Combine(_paths.Covers, DataPaths.CoverFile(id)))) return $"/covers/{DataPaths.CoverFile(id)}";
        return $"https://covers.openlibrary.org/b/id/{id}-{size}.jpg";
    }

    private static string? OpenLibraryUrl(Book b) => b.OpenLibraryKey is null ? null : $"https://openlibrary.org{b.OpenLibraryKey}";
}
