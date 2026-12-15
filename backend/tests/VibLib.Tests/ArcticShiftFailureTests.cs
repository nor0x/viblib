using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VibLib.Core;
using VibLib.Core.Data;
using VibLib.Core.Extraction;
using VibLib.Core.Pipeline;
using VibLib.Core.Sources;

namespace VibLib.Tests;

/// <summary>Arctic Shift answers an overloaded database with 422 "Timeout"; the pipeline must ride that out.</summary>
public sealed class ArcticShiftFailureTests : IDisposable
{
    private const string Timeout = """{"data":null,"error":"Timeout. Maybe slow down a bit"}""";

    /// <summary>A thread with one comment, whose id is derived from the requested post.</summary>
    private static string OneComment(string url)
    {
        var postId = url.Split("t3_")[1].Split('&')[0];
        return $$$"""{"data":[{"kind":"t1","data":{"id":"c_{{{postId}}}","parent_id":"t3_{{{postId}}}","author":"reader","body":"Dune","score":3,"created_utc":1797000000}}]}""";
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("viblib-test").FullName;
    private readonly DataPaths _paths;

    public ArcticShiftFailureTests()
    {
        _paths = new DataPaths(_dir);
        using var db = NewDb();
        db.Database.Migrate();
    }

    private VibLibDb NewDb() => new(VibLibDb.SqliteOptions(_paths.Database));

    private (PipelineRunner Runner, FakeArcticShift Api) NewRunner(Func<string, int, (HttpStatusCode, string)> respond)
    {
        var api = new FakeArcticShift(respond);
        var http = new HttpClient(api);
        var runner = new PipelineRunner(NewDb, new ArcticShiftClient(http, NullLogger<ArcticShiftClient>.Instance, TimeSpan.FromMilliseconds(1)),
            http, new OpenLibraryClient(http, NullLogger<OpenLibraryClient>.Instance), _paths, NullLogger<PipelineRunner>.Instance);
        return (runner, api);
    }

    private void AddPosts(params string[] ids)
    {
        using var db = NewDb();
        foreach (var (id, i) in ids.Select((id, i) => (id, i)))
            db.Posts.Add(new Post { Id = id, Title = id, Permalink = "x", Score = 100 - i, CreatedUtc = DateTimeOffset.UtcNow.AddDays(-20) });
        db.SaveChanges();
    }

    [Fact]
    public async Task Timeouts_are_retried_until_they_pass()
    {
        AddPosts("p1");
        var (runner, api) = NewRunner((url, call) => call <= 5 ? (HttpStatusCode.UnprocessableEntity, Timeout) : (HttpStatusCode.OK, OneComment(url)));

        Assert.Equal(1, await runner.FetchCommentsAsync(refresh: false, CancellationToken.None));
        Assert.Equal(6, api.Calls.Count);
    }

    [Fact]
    public async Task A_thread_that_keeps_failing_is_skipped_and_stays_pending()
    {
        AddPosts("p1", "bad", "p2");
        var (runner, _) = NewRunner((url, _) => url.Contains("t3_bad") ? (HttpStatusCode.UnprocessableEntity, Timeout) : (HttpStatusCode.OK, OneComment(url)));

        await runner.FetchCommentsAsync(refresh: false, CancellationToken.None);

        using var db = NewDb();
        Assert.Null(db.Posts.Find("bad")!.CommentsFetchedAt);
        Assert.NotNull(db.Posts.Find("p1")!.CommentsFetchedAt);
        Assert.NotNull(db.Posts.Find("p2")!.CommentsFetchedAt);
    }

    [Fact]
    public async Task Comments_stage_stops_when_the_archive_is_down()
    {
        AddPosts("p1", "p2", "p3", "p4", "p5");
        var (runner, api) = NewRunner((_, _) => (HttpStatusCode.UnprocessableEntity, Timeout));

        Assert.Equal(0, await runner.FetchCommentsAsync(refresh: false, CancellationToken.None));
        Assert.Equal(["p1", "p2", "p3"], api.Calls.Select(u => u.Split("t3_")[1].Split('&')[0]).Distinct().ToList());
    }

    [Fact]
    public async Task Other_422s_are_not_retried()
    {
        AddPosts("p1");
        var (runner, api) = NewRunner((_, _) => (HttpStatusCode.UnprocessableEntity, """{"data":null,"error":"Invalid link_id"}"""));

        await runner.FetchCommentsAsync(refresh: false, CancellationToken.None);
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task Post_sync_keeps_what_it_got_when_the_archive_fails()
    {
        var created = DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeSeconds();
        var page = $$"""{"data":[{"id":"p1","title":"Rainy","num_comments":40,"created_utc":{{created}},"permalink":"/r/x/p1","url":"https://i.redd.it/abc.jpg"}]}""";
        var (runner, _) = NewRunner((_, call) => call == 1 ? (HttpStatusCode.OK, page) : (HttpStatusCode.UnprocessableEntity, Timeout));

        var added = await runner.SyncPostsAsync(new SyncOptions("BooksThatFeelLikeThis", DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow, 25, null), CancellationToken.None);

        Assert.Equal(1, added);
        using var db = NewDb();
        Assert.Equal("p1", Assert.Single(db.Posts).Id);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakeArcticShift(Func<string, int, (HttpStatusCode, string)> respond) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Calls.Add(url);
            var (status, body) = respond(url, Calls.Count);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
