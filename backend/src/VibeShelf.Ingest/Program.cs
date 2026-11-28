using System.Globalization;
using Anthropic;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;
using VibeShelf.Core.Pipeline;
using VibeShelf.Core.Sources;

const string Usage = """
    VibeShelf ingest – pulls r/BooksThatFeelLikeThis posts, images and book recommendations into SQLite.

    Usage: dotnet run --project backend/src/VibeShelf.Ingest -- <command> [options]

    Commands:
      run         all stages below, in order (default)
      sync        fetch image posts from the Arctic Shift archive
      comments    fetch comment threads for posts that don't have them yet
      images      download post images to the data directory
      extract     find book recommendations in comments and match them to Open Library
      covers      cache Open Library cover images for recommended books

    Options:
      --subreddit <name>      default BooksThatFeelLikeThis
      --after <yyyy-mm-dd>    only posts created on/after this date (default: 30 days ago)
      --before <yyyy-mm-dd>   only posts created before this date (default: now)
      --min-comments <n>      skip posts with fewer comments (default 5)
      --max-posts <n>         stop syncing after n posts
      --extractor <name>      heuristic | claude | auto (default auto: claude when ANTHROPIC_API_KEY is set)
      --model <id>            Claude model for --extractor claude (default claude-opus-5-5)
      --force                 re-run extraction / re-fetch comments for already processed posts
      --concurrency <n>       parallel requests for images and Open Library (default 3)
      --time-limit <minutes>  stop cleanly after this long and keep finished work (exit code 0)
      --data <dir>            data directory (default: VIBESHELF_DATA or ./data at the repo root)
    """;

var opts = ParseArgs(args);
if (opts.ContainsKey("help") || opts.ContainsKey("h"))
{
    Console.WriteLine(Usage);
    return 0;
}

var command = opts.GetValueOrDefault("_command", "run");
if (command is not ("run" or "sync" or "comments" or "images" or "extract" or "covers"))
{
    Console.Error.WriteLine($"Unknown command '{command}'.\n\n{Usage}");
    return 1;
}
var paths = DataPaths.Resolve(opts.GetValueOrDefault("data"));

using var loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; })
    .SetMinimumLevel(LogLevel.Information)
    .AddFilter("System.Net.Http", LogLevel.Warning)
    .AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning));
var log = loggerFactory.CreateLogger("ingest");

var dbOptions = VibeShelfDb.SqliteOptions(paths.Database);
await using (var db = new VibeShelfDb(dbOptions))
{
    await db.Database.MigrateAsync();
    // WAL lets the API keep reading while the pipeline writes; undone again at the end.
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
}

var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
{
    Timeout = TimeSpan.FromSeconds(60),
};
http.DefaultRequestHeaders.UserAgent.ParseAdd(DataPaths.UserAgent);

var runner = new PipelineRunner(
    () => new VibeShelfDb(dbOptions),
    new ArcticShiftClient(http, loggerFactory.CreateLogger<ArcticShiftClient>()),
    http,
    new OpenLibraryClient(http, loggerFactory.CreateLogger<OpenLibraryClient>()),
    paths,
    loggerFactory.CreateLogger<PipelineRunner>());

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
// A time budget (e.g. for CI): stop cleanly and keep what's done instead of being killed mid-write.
using var timeLimit = new CancellationTokenSource();
if (opts.TryGetValue("time-limit", out var minutes)) timeLimit.CancelAfter(TimeSpan.FromMinutes(double.Parse(minutes, CultureInfo.InvariantCulture)));
using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, timeLimit.Token);
var ct = linked.Token;

var force = opts.ContainsKey("force");
var concurrency = int.Parse(opts.GetValueOrDefault("concurrency", "3"));
log.LogInformation("Data directory: {Root}", paths.Root);

try
{
    if (command is "run" or "sync")
    {
        var sync = new SyncOptions(
            opts.GetValueOrDefault("subreddit", "BooksThatFeelLikeThis"),
            ParseDate(opts.GetValueOrDefault("after")) ?? DateTimeOffset.UtcNow.AddDays(-30),
            ParseDate(opts.GetValueOrDefault("before")) ?? DateTimeOffset.UtcNow,
            int.Parse(opts.GetValueOrDefault("min-comments", "5")),
            opts.TryGetValue("max-posts", out var max) ? int.Parse(max) : null);
        log.LogInformation("Syncing r/{Sub} posts from {After:yyyy-MM-dd} to {Before:yyyy-MM-dd}", sync.Subreddit, sync.After, sync.Before);
        await runner.SyncPostsAsync(sync, ct);
    }
    if (command is "run" or "comments") await runner.FetchCommentsAsync(force, ct);
    if (command is "run" or "images") await runner.DownloadImagesAsync(concurrency * 2, ct);
    if (command is "run" or "extract")
    {
        var extractor = CreateExtractor(opts.GetValueOrDefault("extractor", "auto"), opts.GetValueOrDefault("model"));
        log.LogInformation("Extracting with {Extractor}", extractor.Name);
        await runner.ExtractBooksAsync(extractor, force, concurrency, ct);
    }
    if (command is "run" or "covers") await runner.DownloadCoversAsync(concurrency * 2, ct);
}
catch (OperationCanceledException) when (timeLimit.IsCancellationRequested && !cts.IsCancellationRequested)
{
    log.LogWarning("Time limit reached. Finished work is saved; the next run continues from here.");
}
catch (OperationCanceledException)
{
    log.LogWarning("Cancelled. Finished work is saved; re-run to continue.");
    await FinalizeDatabaseAsync();
    return 130;
}

await FinalizeDatabaseAsync();

await using (var db = new VibeShelfDb(dbOptions))
{
    log.LogInformation("Database now has {Posts} posts, {Images} images, {Comments} comments, {Books} books, {Recs} recommendations",
        await db.Posts.CountAsync(), await db.PostImages.CountAsync(), await db.Comments.CountAsync(),
        await db.Books.CountAsync(), await db.Recommendations.CountAsync());
}
return 0;

// Fold the WAL back into vibeshelf.db and leave it in rollback-journal mode, so the database is
// one self-contained file that can be copied or uploaded without its -wal/-shm companions.
async Task FinalizeDatabaseAsync()
{
    SqliteConnection.ClearAllPools();
    await using var db = new VibeShelfDb(dbOptions);
    await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
}

IBookExtractor CreateExtractor(string name, string? model)
{
    var hasKey = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY"));
    if (name == "claude" || name == "auto" && hasKey)
    {
        if (!hasKey) throw new InvalidOperationException("--extractor claude needs ANTHROPIC_API_KEY");
        return new ClaudeBookExtractor(new AnthropicClient(), model ?? ClaudeBookExtractor.DefaultModel,
            loggerFactory.CreateLogger<ClaudeBookExtractor>());
    }
    return new HeuristicBookExtractor();
}

static DateTimeOffset? ParseDate(string? s) =>
    s is null ? null : DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

static Dictionary<string, string> ParseArgs(string[] args)
{
    var result = new Dictionary<string, string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i].StartsWith('-'))
        {
            var key = args[i].TrimStart('-');
            var hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");
            result[key] = hasValue ? args[++i] : "true";
        }
        else if (!result.ContainsKey("_command"))
        {
            result["_command"] = args[i];
        }
    }
    return result;
}
