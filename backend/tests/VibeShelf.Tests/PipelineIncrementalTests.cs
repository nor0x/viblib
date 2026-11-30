using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;
using VibeShelf.Core.Pipeline;
using VibeShelf.Core.Sources;

namespace VibeShelf.Tests;

/// <summary>Runs the real extraction stage against a migrated SQLite file and a fake Open Library.</summary>
public sealed class PipelineIncrementalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vibeshelf-test").FullName;
    private readonly DataPaths _paths;
    private readonly PipelineRunner _runner;

    public PipelineIncrementalTests()
    {
        _paths = new DataPaths(_dir);
        using (var db = NewDb()) db.Database.Migrate();
        var http = new HttpClient(new FakeOpenLibrary());
        _runner = new PipelineRunner(NewDb, new ArcticShiftClient(http, NullLogger<ArcticShiftClient>.Instance), http,
            new OpenLibraryClient(http, NullLogger<OpenLibraryClient>.Instance), _paths, NullLogger<PipelineRunner>.Instance);
    }

    private VibeShelfDb NewDb() => new(VibeShelfDb.SqliteOptions(_paths.Database));

    private void AddComment(string id, string body)
    {
        using var db = NewDb();
        db.Comments.Add(new Comment { Id = id, PostId = "p1", ParentId = "t3_p1", Body = body, Author = "reader", CreatedUtc = DateTimeOffset.UtcNow });
        var post = db.Posts.Find("p1")!;
        post.ExtractedAt = null; // what the comments stage does when a thread grows
        db.SaveChanges();
    }

    [Fact]
    public async Task Second_run_only_extracts_new_comments()
    {
        using (var db = NewDb())
        {
            db.Posts.Add(new Post { Id = "p1", Title = "Spooky", Permalink = "x", CommentsFetchedAt = DateTimeOffset.UtcNow });
            db.SaveChanges();
        }
        AddComment("c1", "Firestarter by Stephen King");
        var extractor = new RecordingExtractor();

        await _runner.ExtractBooksAsync(extractor, force: false, concurrency: 1, CancellationToken.None);
        Assert.Equal(["c1"], extractor.Calls.Single().Comments);

        AddComment("c2", "The Shining by Stephen King");
        await _runner.ExtractBooksAsync(extractor, force: false, concurrency: 1, CancellationToken.None);

        var second = extractor.Calls[1];
        Assert.Equal(["c2"], second.Comments);
        Assert.Equal(["c1"], second.Context);
        using var check = NewDb();
        Assert.Equal(["Firestarter", "The Shining"], check.Recommendations.Select(r => r.Book!.Title).OrderBy(t => t).ToList());
        Assert.All(check.Comments, c => Assert.NotNull(c.ExtractedAt));
        // One saved model call per run, priced.
        Assert.Equal([1000, 1000], check.LlmUsage.OrderBy(u => u.Id).Select(u => u.InputTokens).ToList());
        Assert.All(check.LlmUsage, u => Assert.Equal(0.00015, u.CostUsd!.Value, precision: 10));
    }

    [Theory]
    [InlineData("gpt-6-luna", 1_000_000, 0, 1_000_000, 0.60)]
    [InlineData("gpt-6-luna-2026-09-22", 1_000_000, 500_000, 0, 0.055)]
    public void Gpt6Luna_calls_are_priced(string model, long input, long cached, long output, double expected) =>
        Assert.Equal(expected, LlmPricing.EstimateUsd(model, input, cached, output)!.Value, precision: 10);

    [Theory]
    [InlineData("gpt-6-luna-pro")]
    [InlineData("claude-opus-5-5")]
    public void Other_models_have_no_price(string model) => Assert.Null(LlmPricing.EstimateUsd(model, 1000, 0, 1000));

    [Fact]
    public async Task Duplicate_catalog_works_are_merged()
    {
        using (var db = NewDb())
        {
            db.Posts.Add(new Post { Id = "p1", Title = "Spooky", Permalink = "x", CommentsFetchedAt = DateTimeOffset.UtcNow });
            db.Comments.AddRange(
                new Comment { Id = "c1", PostId = "p1", ParentId = "t3_p1", Body = "a" },
                new Comment { Id = "c2", PostId = "p1", ParentId = "t3_p1", Body = "b" });
            var a = new Book { Title = "Blood Over Bright Haven", Author = "M.L. Wang", NormalizedKey = "ol:/works/A" };
            var b = new Book { Title = "Blood Over Bright Haven", Author = "M. L. Wang", NormalizedKey = "ol:/works/B" };
            db.Books.AddRange(a, b);
            db.SaveChanges();
            db.Recommendations.AddRange(
                new Recommendation { PostId = "p1", BookId = a.Id, CommentId = "c1", MentionText = "x", Extractor = "t" },
                new Recommendation { PostId = "p1", BookId = b.Id, CommentId = "c1", MentionText = "x", Extractor = "t" },
                new Recommendation { PostId = "p1", BookId = b.Id, CommentId = "c2", MentionText = "x", Extractor = "t" });
            db.SaveChanges();
        }

        Assert.Equal(1, await _runner.MergeDuplicateBooksAsync(CancellationToken.None));

        using var check = NewDb();
        var book = Assert.Single(check.Books);
        Assert.Equal(["c1", "c2"], check.Recommendations.Where(r => r.BookId == book.Id).Select(r => r.CommentId).OrderBy(x => x).ToList());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class RecordingExtractor : IBookExtractor
    {
        public List<(string[] Comments, string[] Context)> Calls { get; } = [];
        public string Name => "test";

        public Task<BookExtraction> ExtractAsync(Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct)
        {
            Calls.Add(([.. comments.Select(c => c.Id)], [.. context.Select(c => c.Id)]));
            return Task.FromResult(new BookExtraction(
                comments.SelectMany(c => HeuristicCandidateExtractor.Extract(c.Id, c.Body, c.IsTopLevel)).ToList(),
                LlmPricing.Usage(post.Id, "gpt-6-luna", inputTokens: 1000 * comments.Count, cachedInputTokens: 0, outputTokens: 100)));
        }
    }

    /// <summary>Answers every search with one popular work whose title is the query.</summary>
    private sealed class FakeOpenLibrary : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var title = query["title"] ?? "";
            var json = JsonSerializer.Serialize(new
            {
                docs = new[] { new { key = $"/works/{title.Replace(' ', '_')}", title, author_name = new[] { query["author"] ?? "Stephen King" }, edition_count = 50, readinglog_count = 5000 } },
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
