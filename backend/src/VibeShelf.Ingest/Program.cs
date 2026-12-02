using System.Globalization;
using Anthropic;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpenAI.Chat;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;
using VibeShelf.Core.Pipeline;
using VibeShelf.Core.Search;
using VibeShelf.Core.Sources;
using VibeShelf.Ingest;

const string Usage = """
    VibeShelf ingest – pulls r/BooksThatFeelLikeThis posts, images and book recommendations into SQLite.

    Usage: dotnet run --project backend/src/VibeShelf.Ingest -- <command> [options]

    Commands:
      run         all stages below, in order (default)
      sync        fetch image posts from the Arctic Shift archive
      comments    fetch comment threads for posts that don't have them yet
      images      download post images to the data directory (as WebP, with 400px thumbnails)
      extract     find book recommendations in comments and match them to Open Library
      covers      cache Open Library cover images for recommended books
      index       rebuild the search index (also done at the end of every command)
      migrate-images  one-off: convert pre-WebP images and covers in the data directory, upload them
                  to blob storage and update the database (then push --database-only); falls back to
                  MONSTERASP_URL for files missing locally

    Live site (SFTP; needs MONSTERASP_HOST, MONSTERASP_USERNAME, MONSTERASP_PASSWORD;
    images go to Azure blob storage and need AZURE_BLOB_SAS_URL):
      pull        take the ingest lock and download the live database into the data directory
      push        upload new images, thumbnails and covers to blob storage, swap in the database,
                  release the lock
                  (--files-only / --database-only do half; --force overwrites a newer live database)
      lock        take the ingest lock without pulling (--force takes over a lock held by another run)
      unlock      release the ingest lock (--force removes someone else's)
      purge-host-media  delete App_Data/images, covers and thumbs on the host (needs --yes;
                  --only thumbs,covers limits it to those folders)
      These exit with code 3 when another run holds the lock or published in between.

    Options:
      --subreddit <name>      default BooksThatFeelLikeThis
      --after <yyyy-mm-dd>    only posts created on/after this date (default: 30 days ago)
      --before <yyyy-mm-dd>   only posts created before this date (default: now)
      --min-comments <n>      skip posts with fewer comments (default 5)
      --max-posts <n>         stop syncing after n posts
      --extractor <name>      heuristic | claude | openai | auto (default auto: claude when ANTHROPIC_API_KEY
                              is set, else openai when OPENAI_API_KEY is set, else heuristic)
      --model <id>            model for the claude (default claude-opus-5-5) or openai (default gpt-6-luna) extractor
      --force                 re-run extraction / re-fetch comments for already processed posts
      --concurrency <n>       parallel requests for images and Open Library (default 3)
      --time-limit <minutes>  stop cleanly after this long and keep finished work (exit code 0)
      --data <dir>            data directory (default: VIBESHELF_DATA or ./data at the repo root)
      --owner <name>          who holds the ingest lock (default: VIBESHELF_LOCK_OWNER or local:<machine>)
    """;

var opts = ParseArgs(args);
if (opts.ContainsKey("help") || opts.ContainsKey("h"))
{
    Console.WriteLine(Usage);
    return 0;
}

var command = opts.GetValueOrDefault("_command", "run");
if (command is not ("run" or "sync" or "comments" or "images" or "extract" or "covers" or "index" or "migrate-images"
    or "pull" or "push" or "lock" or "unlock" or "purge-host-media"))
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

if (command is "pull" or "push" or "lock" or "unlock" or "purge-host-media")
    return await LiveSiteCommandAsync();

var blobs = BlobStore.FromEnvironment(loggerFactory.CreateLogger<BlobStore>());
if (command == "migrate-images" && blobs is null)
{
    log.LogError("Set {Variable} (e.g. in .env) to upload images to blob storage.", BlobStore.SasVariable);
    return 1;
}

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

// Check the extractor settings before any stage runs, not an hour in when extraction starts.
IBookExtractor? extractor = null;
if (command is "run" or "extract")
{
    try
    {
        extractor = CreateExtractor(opts.GetValueOrDefault("extractor", "auto"), opts.GetValueOrDefault("model"));
    }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
    {
        log.LogError("{Message}", ex.Message);
        return 1;
    }
}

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
        log.LogInformation("Extracting with {Extractor}", extractor!.Name);
        await runner.ExtractBooksAsync(extractor, force, concurrency, ct);
    }
    if (command is "run" or "covers") await runner.DownloadCoversAsync(ct);
    if (command == "migrate-images")
    {
        var siteUrl = Environment.GetEnvironmentVariable("MONSTERASP_URL") is { Length: > 0 } url ? url : null;
        await new ImageMigration(() => new VibeShelfDb(dbOptions), paths, blobs!, http, siteUrl, loggerFactory.CreateLogger<ImageMigration>())
            .RunAsync(Math.Max(concurrency, 8), ct);
    }
}
catch (OperationCanceledException) when (timeLimit.IsCancellationRequested && !cts.IsCancellationRequested)
{
    log.LogWarning("Time limit reached. Finished work is saved; the next run continues from here.");
}
catch (Exception ex) when (PipelineRunner.IsAccountError(ex))
{
    // Already logged by the pipeline; fail the run (and any CI job) without a stack trace.
    await FinalizeDatabaseAsync();
    return 2;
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

// Refresh the search index with whatever this run saved, then fold the WAL back into vibeshelf.db
// and leave it in rollback-journal mode, so the database is one self-contained file that can be
// copied or uploaded without its -wal/-shm companions.
async Task FinalizeDatabaseAsync()
{
    await using (var indexDb = new VibeShelfDb(dbOptions))
    {
        await SearchIndex.RebuildAsync(indexDb);
        log.LogInformation("Search index rebuilt");
    }
    SqliteConnection.ClearAllPools();
    await using var db = new VibeShelfDb(dbOptions);
    await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
}

// pull / push / lock / unlock: move data between this machine and the live site.
async Task<int> LiveSiteCommandAsync()
{
    if (LiveSiteOptions.FromEnvironment() is not { } site)
    {
        log.LogError("Set MONSTERASP_HOST, MONSTERASP_USERNAME and MONSTERASP_PASSWORD (e.g. in .env) to reach the live site.");
        return 1;
    }
    var live = new LiveSite(site, paths, loggerFactory.CreateLogger<LiveSite>());
    var owner = opts.GetValueOrDefault("owner") ?? LiveSite.DefaultOwner;
    var force = opts.ContainsKey("force");
    try
    {
        switch (command)
        {
            case "lock":
                live.Lock(owner, force);
                break;
            case "unlock":
                live.Unlock(owner, force);
                break;
            case "purge-host-media":
                if (!opts.ContainsKey("yes"))
                {
                    log.LogError("This deletes App_Data/images, covers and thumbs on the live host. Check the site serves images from blob storage, then add --yes.");
                    return 1;
                }
                string[] media = ["images", "covers", "thumbs"];
                var folders = opts.TryGetValue("only", out var only) ? only.Split(',', StringSplitOptions.TrimEntries) : media;
                if (folders.Except(media).ToList() is { Count: > 0 } unknown)
                {
                    log.LogError("--only takes images, covers and/or thumbs, not {Unknown}", string.Join(", ", unknown));
                    return 1;
                }
                await live.PurgeMediaFoldersAsync(folders, int.Parse(opts.GetValueOrDefault("concurrency", "4")), CancellationToken.None);
                break;
            case "pull":
                live.Lock(owner, force);
                live.PullDatabase();
                break;
            case "push":
                if (!opts.ContainsKey("database-only"))
                {
                    if (BlobStore.FromEnvironment(loggerFactory.CreateLogger<BlobStore>()) is not { } blobStore)
                    {
                        log.LogError("Set {Variable} (e.g. in .env) to upload images to blob storage.", BlobStore.SasVariable);
                        return 1;
                    }
                    await blobStore.PushMissingAsync(paths, CancellationToken.None);
                }
                if (!opts.ContainsKey("files-only"))
                {
                    await live.PushDatabaseAsync(force, CancellationToken.None);
                    live.Unlock(owner);
                }
                break;
        }
        return 0;
    }
    catch (LiveSiteConflictException ex)
    {
        log.LogWarning("{Message}", ex.Message);
        return 3;
    }
    // Missing pull, wrong password, host unreachable: a clear message, not a stack trace.
    catch (Exception ex) when (ex is InvalidOperationException or Renci.SshNet.Common.SshException
                                   or System.Net.Sockets.SocketException or IOException or Azure.RequestFailedException)
    {
        log.LogError("{Command} failed: {Message}", command, ex.Message);
        return 1;
    }
}

IBookExtractor CreateExtractor(string name, string? model)
{
    var anthropicKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
    var openAiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    // auto: Claude, then OpenAI, then the free heuristics, depending on which keys are present.
    if (name == "auto")
        name = !string.IsNullOrWhiteSpace(anthropicKey) ? "claude" : !string.IsNullOrWhiteSpace(openAiKey) ? "openai" : "heuristic";

    switch (name)
    {
        case "claude":
            if (string.IsNullOrWhiteSpace(anthropicKey)) throw new InvalidOperationException("--extractor claude needs ANTHROPIC_API_KEY");
            return new ClaudeBookExtractor(new AnthropicClient(), model ?? ClaudeBookExtractor.DefaultModel,
                loggerFactory.CreateLogger<ClaudeBookExtractor>());
        case "openai":
            if (string.IsNullOrWhiteSpace(openAiKey)) throw new InvalidOperationException("--extractor openai needs OPENAI_API_KEY");
            var openAiModel = model ?? OpenAiBookExtractor.DefaultModel;
            return new OpenAiBookExtractor(new ChatClient(openAiModel, openAiKey), openAiModel,
                loggerFactory.CreateLogger<OpenAiBookExtractor>());
        case "heuristic":
            return new HeuristicBookExtractor();
        default:
            throw new ArgumentException($"Unknown extractor '{name}'. Use heuristic, claude, openai or auto.");
    }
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
