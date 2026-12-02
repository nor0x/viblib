using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;
using VibeShelf.Core.Pipeline;
using VibeShelf.Core.Sources;

namespace VibeShelf.Tests;

/// <summary>The covers stage against a scripted Open Library: pacing, 429 back-off, placeholders.</summary>
public sealed class CoverDownloadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vibeshelf-covers").FullName;
    private readonly DataPaths _paths;
    private static readonly CoverPacing Fast = new(2, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(600));

    public CoverDownloadTests()
    {
        _paths = new DataPaths(_dir);
        using var db = NewDb();
        db.Database.Migrate();
        db.Posts.Add(new Post { Id = "p1", Title = "t", Permalink = "x" });
        for (var i = 1; i <= 6; i++) db.Comments.Add(new Comment { Id = $"c{i}", PostId = "p1", ParentId = "t3_p1", Body = "b" });
        // Recommended 3x, 1x and 2x: downloads should go A, C, B.
        db.Books.AddRange(
            new Book { Id = 1, Title = "A", NormalizedKey = "a", CoverId = 101 },
            new Book { Id = 2, Title = "B", NormalizedKey = "b", CoverId = 102 },
            new Book { Id = 3, Title = "C", NormalizedKey = "c", CoverId = 103 });
        db.SaveChanges();
        foreach (var (book, comment) in new[] { (1, "c1"), (1, "c2"), (1, "c3"), (2, "c4"), (3, "c5"), (3, "c6") })
            db.Recommendations.Add(new Recommendation { PostId = "p1", BookId = book, CommentId = comment, MentionText = "m", Extractor = "t" });
        db.SaveChanges();
    }

    private VibeShelfDb NewDb() => new(VibeShelfDb.SqliteOptions(_paths.Database));

    private PipelineRunner Runner(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler);
        return new PipelineRunner(NewDb, new ArcticShiftClient(http, NullLogger<ArcticShiftClient>.Instance), http,
            new OpenLibraryClient(http, NullLogger<OpenLibraryClient>.Instance), _paths, NullLogger<PipelineRunner>.Instance);
    }

    [Fact]
    public async Task Backs_off_on_429_retries_and_downloads_most_recommended_first()
    {
        // First two requests are refused; then real covers, except 102 which only has the placeholder.
        var server = new ScriptedCovers(refuseFirst: 2, placeholderFor: [102]);
        // One worker: with two, the first two covers start together and either may reach the
        // server first; the order covers are started in is what the stage controls.
        var ok = await Runner(server).DownloadCoversAsync(CancellationToken.None, Fast with { Workers = 1 });

        Assert.Equal(2, ok);
        using var db = NewDb();
        Assert.NotNull(db.Books.Single(b => b.Id == 1).CoverCachedAt);
        Assert.NotNull(db.Books.Single(b => b.Id == 3).CoverCachedAt);
        // Stored as WebP.
        var cover = File.ReadAllBytes(Path.Combine(_paths.Covers, "101-M.webp"));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(cover, 8, 4));
        // A placeholder means there is no image: the id is dropped so later runs stop asking.
        Assert.Null(db.Books.Single(b => b.Id == 2).CoverId);

        // Most-recommended first, and the refused cover (A, twice) kept its place at the front.
        Assert.Equal([101, 103, 102], server.Served.ToList());
        // Nothing was asked during the back-off.
        Assert.Equal(0, server.RequestsDuringPause(TimeSpan.FromMilliseconds(140)));
    }

    [Fact]
    public async Task Gives_up_for_the_run_when_the_server_keeps_refusing()
    {
        var server = new ScriptedCovers(refuseFirst: int.MaxValue, placeholderFor: []);
        var clock = Stopwatch.StartNew();
        var ok = await Runner(server).DownloadCoversAsync(CancellationToken.None, Fast);

        Assert.Equal(0, ok);
        // A handful of polite attempts, not one failing request per remaining cover.
        Assert.InRange(server.Requests, 3, 12);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        using var db = NewDb();
        Assert.All(db.Books, b => Assert.Null(b.CoverCachedAt));
        Assert.Equal(3, db.Books.Count(b => b.CoverId != null)); // nothing lost: next run tries again
    }

    [Fact]
    public async Task Honours_retry_after_from_the_server()
    {
        var server = new ScriptedCovers(refuseFirst: 1, placeholderFor: [], retryAfter: TimeSpan.FromSeconds(1));
        var clock = Stopwatch.StartNew();
        await Runner(server).DownloadCoversAsync(CancellationToken.None, Fast with { MaxBackoff = TimeSpan.FromSeconds(5) });
        Assert.True(server.RequestsDuringPause(TimeSpan.FromMilliseconds(950)) <= 1, $"{server.RequestsDuringPause(TimeSpan.FromMilliseconds(950))} requests during the 1s Retry-After");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class ScriptedCovers(int refuseFirst, long[] placeholderFor, TimeSpan? retryAfter = null) : HttpMessageHandler
    {
        private static readonly byte[] Cover = TestImages.Jpeg(180, 270);
        private int _requests;
        private DateTimeOffset? _firstRefusal;
        private readonly ConcurrentQueue<DateTimeOffset> _times = new();
        public int Requests => _requests;
        public ConcurrentQueue<long> Served { get; } = new();

        /// <summary>
        /// Requests that arrived within <paramref name="window"/> after the first refusal (not counting
        /// it). Counting rather than timing: on a loaded machine the other worker's request, already
        /// under way when the 429 came in, can arrive tens of milliseconds later.
        /// </summary>
        public int RequestsDuringPause(TimeSpan window) =>
            _firstRefusal is { } first ? _times.Count(t => t > first && t - first < window) : 0;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _requests);
            var now = DateTimeOffset.UtcNow;
            _times.Enqueue(now);
            var id = long.Parse(request.RequestUri!.Segments[^1].Split('-')[0]);
            if (n <= refuseFirst)
            {
                _firstRefusal ??= now;
                var refused = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                if (retryAfter is { } r) refused.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(r);
                return Task.FromResult(refused);
            }
            Served.Enqueue(id);
            var body = placeholderFor.Contains(id) ? new byte[100] : Cover;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }
}
