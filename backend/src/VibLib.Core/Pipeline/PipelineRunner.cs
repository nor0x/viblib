using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VibLib.Core.Data;
using VibLib.Core.Extraction;
using VibLib.Core.Sources;

namespace VibLib.Core.Pipeline;

public record SyncOptions(string Subreddit, DateTimeOffset After, DateTimeOffset Before, int MinComments, int? MaxPosts);

/// <summary>
/// How the covers stage paces Open Library: a few workers with a gap between requests, and on a
/// 429 a pause that starts at <see cref="FirstBackoff"/> and doubles up to <see cref="MaxBackoff"/>.
/// </summary>
public sealed record CoverPacing(int Workers, TimeSpan Gap, TimeSpan FirstBackoff, TimeSpan MaxBackoff)
{
    /// <summary>About two covers a second; at most ~7,000 in an hour without refusals.</summary>
    public static readonly CoverPacing Default = new(2, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(10));
}

/// <summary>
/// The ingestion pipeline. Each stage is idempotent and only picks up work that is still
/// pending, so stages can be run separately, re-run after a crash, or scheduled.
/// </summary>
public class PipelineRunner(
    Func<VibLibDb> dbFactory,
    ArcticShiftClient arcticShift,
    HttpClient imageHttp,
    OpenLibraryClient openLibrary,
    DataPaths paths,
    ILogger<PipelineRunner> logger)
{
    /// <summary>Stage 1: upsert image posts (and refresh scores of known ones).</summary>
    public async Task<int> SyncPostsAsync(SyncOptions options, CancellationToken ct)
    {
        await using var db = dbFactory();
        int added = 0, updated = 0, skipped = 0;
        var batch = new List<SourcePost>();

        async Task FlushAsync()
        {
            var ids = batch.Select(p => p.Id).ToList();
            var existing = await db.Posts.Include(p => p.Images).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (var sp in batch)
            {
                if (existing.TryGetValue(sp.Id, out var post))
                {
                    post.Score = sp.Score;
                    post.NumComments = sp.NumComments;
                    post.Flair = sp.Flair;
                    updated++;
                    continue;
                }
                db.Posts.Add(new Post
                {
                    Id = sp.Id,
                    Title = sp.Title,
                    Author = sp.Author,
                    Flair = sp.Flair,
                    SelfText = sp.SelfText,
                    Score = sp.Score,
                    NumComments = sp.NumComments,
                    Over18 = sp.Over18,
                    CreatedUtc = sp.CreatedUtc,
                    Permalink = sp.Permalink,
                    IngestedAt = DateTimeOffset.UtcNow,
                    Images = sp.Images.Select((img, i) => new PostImage
                    {
                        PostId = sp.Id,
                        Position = i,
                        MediaId = img.MediaId,
                        SourceUrl = img.SourceUrl,
                        PreviewUrl = img.PreviewUrl,
                        Width = img.Width,
                        Height = img.Height,
                        Caption = img.Caption,
                    }).ToList(),
                });
                added++;
            }
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            batch.Clear();
        }

        try
        {
            await foreach (var sp in arcticShift.GetPostsAsync(options.Subreddit, options.After, options.Before, ct))
            {
                if (sp.IsRemoved || sp.Images.Count == 0 || sp.NumComments < options.MinComments)
                {
                    skipped++;
                    continue;
                }
                batch.Add(sp);
                if (batch.Count >= 100) await FlushAsync();
                if (options.MaxPosts is { } max && added + updated + batch.Count >= max) break;
            }
        }
        // Arctic Shift still failing after retries: keep what was synced and let the later stages
        // run; the next run covers the same window again.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError("Post sync stopped early, Arctic Shift kept failing: {Error}", ex.Message);
        }
        if (batch.Count > 0) await FlushAsync();

        logger.LogInformation("Posts: {Added} added, {Updated} refreshed, {Skipped} skipped (no images, removed or too few comments)",
            added, updated, skipped);
        return added;
    }

    private const int MaxCommentFailuresInARow = 3;

    /// <summary>
    /// Stage 2: fetch comment trees for posts that don't have them yet. Threads keep growing for
    /// a few days, so posts younger than a week are re-fetched when the last fetch is 12h old.
    /// </summary>
    public async Task<int> FetchCommentsAsync(bool refresh, CancellationToken ct)
    {
        var weekAgo = DateTimeOffset.UtcNow.AddDays(-7);
        var stale = DateTimeOffset.UtcNow.AddHours(-12);
        List<string> postIds;
        await using (var db = dbFactory())
        {
            postIds = await db.Posts.Where(p => refresh || p.CommentsFetchedAt == null ||
                                                p.CreatedUtc > weekAgo && p.CommentsFetchedAt < stale)
                .OrderByDescending(p => p.Score).Select(p => p.Id).ToListAsync(ct);
        }

        var total = 0;
        var done = 0;
        var failed = 0;
        var failedInARow = 0;
        foreach (var postId in postIds)
        {
            IReadOnlyList<SourceComment> comments;
            try
            {
                comments = await arcticShift.GetCommentsAsync(postId, ct);
                failedInARow = 0;
            }
            // One thread Arctic Shift can't serve shouldn't sink the run; it stays pending for the
            // next one. Several in a row means the archive is down, so stop asking.
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                failed++;
                logger.LogError("Comments failed for post {PostId}, will retry next run: {Error}", postId, ex.Message);
                if (++failedInARow < MaxCommentFailuresInARow) continue;
                logger.LogError("Comments: Arctic Shift failed {Count} posts in a row, skipping the rest until the next run", failedInARow);
                break;
            }
            await using var db = dbFactory();
            var known = await db.Comments.Where(c => c.PostId == postId).ToDictionaryAsync(c => c.Id, ct);
            foreach (var sc in comments)
            {
                if (sc.Author == "AutoModerator") continue;
                if (known.TryGetValue(sc.Id, out var existing))
                {
                    existing.Score = sc.Score;
                    if (sc.Body is not ("[deleted]" or "[removed]")) existing.Body = sc.Body;
                    continue;
                }
                db.Comments.Add(new Comment
                {
                    Id = sc.Id,
                    PostId = postId,
                    ParentId = sc.ParentId,
                    Author = sc.Author,
                    Body = sc.Body,
                    Score = sc.Score,
                    CreatedUtc = sc.CreatedUtc,
                });
                total++;
            }
            var post = await db.Posts.FirstAsync(p => p.Id == postId, ct);
            post.CommentsFetchedAt = DateTimeOffset.UtcNow;
            // New comments invalidate earlier extraction results.
            if (comments.Count > known.Count) post.ExtractedAt = null;
            await db.SaveChangesAsync(ct);

            if (++done % 25 == 0) logger.LogInformation("Comments: {Done}/{Count} posts", done, postIds.Count);
        }
        logger.LogInformation("Comments: {Total} new comments across {Count} posts", total, done);
        if (failed > 0) logger.LogWarning("Comments: {Failed} of {Count} posts failed and stay pending", failed, postIds.Count);
        return total;
    }

    /// <summary>
    /// Stage 3: download images so the archive survives deleted Reddit posts. Each is stored as WebP
    /// (animations as they came) next to a 400px WebP thumbnail for the moodboard.
    /// </summary>
    public async Task<int> DownloadImagesAsync(int concurrency, CancellationToken ct)
    {
        var imageDirectory = paths.Images;
        Directory.CreateDirectory(imageDirectory);
        Directory.CreateDirectory(paths.Thumbs);
        List<PostImage> pending;
        await using (var db = dbFactory())
        {
            pending = await db.PostImages.Where(i => i.LocalFile == null && i.DownloadError == null).ToListAsync(ct);
        }

        var ok = 0;
        try
        {
            await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
                async (img, token) =>
                {
                    try
                    {
                        var url = img.PreviewUrl ?? img.SourceUrl;
                        using var response = await imageHttp.GetAsync(url, token);
                        response.EnsureSuccessStatusCode();
                        var bytes = await response.Content.ReadAsByteArrayAsync(token);
                        if (ImageEncoder.Encode(bytes) is not { } encoded)
                        {
                            img.DownloadError = "not a readable image";
                            logger.LogWarning("Image {Url} could not be decoded", img.SourceUrl);
                            return;
                        }
                        var file = $"{img.PostId}-{img.Position}{encoded.Extension}";
                        await DataPaths.WriteAtomicAsync(Path.Combine(paths.Thumbs, DataPaths.ThumbFile(file)), encoded.Thumb, token);
                        await DataPaths.WriteAtomicAsync(Path.Combine(imageDirectory, file), encoded.Full, token);
                        img.LocalFile = file;
                        img.Width ??= encoded.Width;
                        img.Height ??= encoded.Height;
                        img.DownloadedAt = DateTimeOffset.UtcNow;
                        Interlocked.Increment(ref ok);
                    }
                    catch (HttpRequestException ex)
                    {
                        img.DownloadError = ex.StatusCode is { } s ? $"HTTP {(int)s}" : ex.Message;
                        logger.LogWarning("Image {Url} failed: {Error}", img.SourceUrl, img.DownloadError);
                    }
                    catch (TaskCanceledException) when (!token.IsCancellationRequested)
                    {
                        // Timeout: leave it pending for the next run.
                        logger.LogWarning("Image {Url} timed out", img.SourceUrl);
                    }
                });
        }
        finally
        {
            // Record downloaded files even when the run is cancelled.
            await using var db = dbFactory();
            db.PostImages.UpdateRange(pending.Where(i => i.LocalFile != null || i.DownloadError != null));
            await db.SaveChangesAsync(CancellationToken.None);
        }
        logger.LogInformation("Images: {Ok}/{Count} downloaded", ok, pending.Count);
        return ok;
    }

    /// <summary>
    /// Stage 5: cache Open Library covers locally. covers.openlibrary.org redirects to
    /// archive.org, which is often slow; serving our own copy keeps the shelf snappy.
    ///
    /// Open Library answers bursts with 429 Too Many Requests: fired 8 at a time, about 1,500 covers
    /// got through and the remaining 13,000 requests all failed within minutes. So this asks at a
    /// steady pace, and on a 429 everyone pauses for as long as the server says (or an increasing
    /// backoff), the cover goes back in the queue, and the stage gives up for this run only when the
    /// server still refuses at the longest pause. Most-recommended books go first.
    /// </summary>
    public async Task<int> DownloadCoversAsync(CancellationToken ct, CoverPacing? pacing = null)
    {
        pacing ??= CoverPacing.Default;
        Directory.CreateDirectory(paths.Covers);
        List<long> pending;
        await using (var db = dbFactory())
        {
            // Tracked in the database rather than by file, so a fresh machine (CI) with only the
            // database doesn't download every cover again.
            pending = (await db.Books.Where(b => b.CoverId != null && b.CoverCachedAt == null && b.Recommendations.Any())
                    .Select(b => new { CoverId = b.CoverId!.Value, Recommendations = b.Recommendations.Count() })
                    .ToListAsync(ct))
                .OrderByDescending(b => b.Recommendations)
                .Select(b => b.CoverId).Distinct().ToList();
        }
        if (pending.Count == 0) return 0;

        // Keyed by popularity rank, so a refused cover goes back to its place at the front instead
        // of behind everything else (the most-recommended covers are asked for, and refused, first).
        var queue = new PriorityQueue<long, int>(pending.Select((id, rank) => (id, rank)));
        var rank = pending.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        bool Next(out long id)
        {
            lock (queue) return queue.TryDequeue(out id, out _);
        }
        void Retry(long id)
        {
            lock (queue) queue.Enqueue(id, rank[id]);
        }
        int Left()
        {
            lock (queue) return queue.Count;
        }
        var cached = new System.Collections.Concurrent.ConcurrentBag<long>();
        var noCover = new System.Collections.Concurrent.ConcurrentBag<long>();
        var ok = 0;
        var gate = new object();
        var pauseUntil = DateTimeOffset.MinValue;
        var pausedAt = DateTimeOffset.MinValue;
        var backoff = pacing.FirstBackoff;
        var refusedAtLongestPause = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task Worker()
        {
            while (!stop.IsCancellationRequested && Next(out var coverId))
            {
                TimeSpan wait;
                lock (gate) wait = pauseUntil - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, stop.Token);

                var target = Path.Combine(paths.Covers, DataPaths.CoverFile(coverId));
                if (File.Exists(target))
                {
                    cached.Add(coverId);
                    continue;
                }
                var requestedAt = DateTimeOffset.UtcNow;
                try
                {
                    using var response = await imageHttp.GetAsync($"https://covers.openlibrary.org/b/id/{coverId}-M.jpg", stop.Token);
                    if (response.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
                    {
                        Retry(coverId);
                        SlowDown(requestedAt, response.Headers.RetryAfter);
                        continue;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        logger.LogWarning("Cover {CoverId}: HTTP {Status}; trying again next run", coverId, (int)response.StatusCode);
                        continue;
                    }
                    var bytes = await response.Content.ReadAsByteArrayAsync(stop.Token);
                    // Under 1 KB is Open Library's placeholder for ids without an image; something that
                    // doesn't decode is no more use. Either way there is no cover to get.
                    if (bytes.Length < 1000 || ImageEncoder.EncodeStill(bytes) is not { } webp)
                    {
                        noCover.Add(coverId);
                        continue;
                    }
                    await DataPaths.WriteAtomicAsync(target, webp, stop.Token);
                    cached.Add(coverId);
                    lock (gate)
                    {
                        backoff = pacing.FirstBackoff;
                        refusedAtLongestPause = 0;
                    }
                    var n = Interlocked.Increment(ref ok);
                    if (n % 200 == 0) logger.LogInformation("Covers: {Ok} downloaded, {Left} to go", n, Left());
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
                {
                    logger.LogWarning("Cover {CoverId} failed: {Error}; trying again next run", coverId, ex.Message);
                }
                await Task.Delay(pacing.Gap, stop.Token);
            }
        }

        // Pause every worker: for as long as the server asks, else for a backoff that doubles each time.
        void SlowDown(DateTimeOffset requestedAt, System.Net.Http.Headers.RetryConditionHeaderValue? retryAfter)
        {
            lock (gate)
            {
                // A request that was already under way when another worker paused is part of that same
                // refusal. (Comparing with the pause's end instead fails at the edge: timers wake a
                // little early, and a fresh refusal then looked "already handled", setting off a burst.)
                if (requestedAt < pausedAt) return;
                if (backoff >= pacing.MaxBackoff && ++refusedAtLongestPause >= 3)
                {
                    logger.LogWarning("Open Library keeps refusing cover downloads; stopping for this run ({Left} left)", Left());
                    stop.Cancel();
                    return;
                }
                var asked = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null);
                var wait = asked is { } a && a > TimeSpan.Zero ? (a < pacing.MaxBackoff ? a : pacing.MaxBackoff) : backoff;
                pausedAt = DateTimeOffset.UtcNow;
                pauseUntil = pausedAt + wait;
                backoff = backoff * 2 < pacing.MaxBackoff ? backoff * 2 : pacing.MaxBackoff;
                logger.LogInformation("Open Library asked to slow down; pausing covers for {Seconds:0}s", wait.TotalSeconds);
            }
        }

        try
        {
            await Task.WhenAll(Enumerable.Range(0, pacing.Workers).Select(_ => Worker()));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // We gave up on Open Library for this run; what's done is kept below.
        }
        finally
        {
            // Record progress even when the run is cancelled.
            await using var db = dbFactory();
            var done = cached.ToHashSet();
            await db.Books.Where(b => b.CoverId != null && done.Contains(b.CoverId.Value))
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.CoverCachedAt, DateTimeOffset.UtcNow), CancellationToken.None);
            // No image behind the id: forget it, so the site shows a generated cover and later runs
            // stop asking.
            var none = noCover.ToHashSet();
            await db.Books.Where(b => b.CoverId != null && none.Contains(b.CoverId.Value))
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.CoverId, (long?)null), CancellationToken.None);
        }
        logger.LogInformation("Covers: {Ok} downloaded, {None} without an image, {Left} left for the next run", ok, noCover.Count, Left());
        return ok;
    }

    /// <summary>Stage 4: extract book mentions from comments and resolve them to catalog books.</summary>
    public async Task<int> ExtractBooksAsync(IBookExtractor extractor, bool force, int concurrency, CancellationToken ct, int lookupConcurrency = 6)
    {
        BookLookupCache cache;
        List<string> postIds;
        await using (var db = dbFactory())
        {
            cache = await BookLookupCache.LoadAsync(db, ct);
            // A language-model extractor also upgrades posts the heuristics handled earlier
            // (never the other way round), so adding an API key improves the existing archive.
            var upgradeHeuristic = extractor is not HeuristicBookExtractor;
            var heuristicName = new HeuristicBookExtractor().Name;
            postIds = await db.Posts
                .Where(p => p.CommentsFetchedAt != null &&
                            (force || p.ExtractedAt == null || upgradeHeuristic && p.ExtractedWith == heuristicName))
                .OrderByDescending(p => p.Score).Select(p => p.Id).ToListAsync(ct);
        }
        await MergeDuplicateBooksAsync(ct);
        var resolver = new BookResolver(openLibrary, cache, maxConcurrency: lookupConcurrency);
        var bookLock = new SemaphoreSlim(1);
        var total = 0;
        var done = 0;
        var calls = new List<LlmUsage>();

        // Saved as soon as the model answers: the call is paid for even if resolving its books
        // fails or the run is cancelled before the post is saved.
        async Task SaveUsageAsync(LlmUsage usage)
        {
            await bookLock.WaitAsync(CancellationToken.None);
            try
            {
                await using var db = dbFactory();
                db.LlmUsage.Add(usage);
                await db.SaveChangesAsync(CancellationToken.None);
                calls.Add(usage);
            }
            finally
            {
                bookLock.Release();
            }
        }

        try
        {
            await Parallel.ForEachAsync(postIds, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
                async (postId, token) =>
                {
                    Post post;
                    List<Comment> comments;
                    HashSet<(int BookId, string CommentId)> existing;
                    await using (var db = dbFactory())
                    {
                        post = await db.Posts.AsNoTracking().FirstAsync(p => p.Id == postId, token);
                        comments = await db.Comments.AsNoTracking().Where(c => c.PostId == postId).ToListAsync(token);
                        existing = (await db.Recommendations.Where(r => r.PostId == postId)
                            .Select(r => new { r.BookId, r.CommentId }).ToListAsync(token))
                            .Select(r => (r.BookId, r.CommentId)).ToHashSet();
                    }

                    // Same extractor as last time: only comments it hasn't seen yet, with the rest as
                    // context. Threads keep growing for days, and resending them whole each run cost
                    // about 3x the tokens. A different extractor (or --force) redoes the whole thread.
                    var incremental = !force && post.ExtractedWith == extractor.Name;
                    var pending = incremental ? comments.Where(c => c.ExtractedAt == null).ToList() : comments;
                    var context = incremental ? comments.Where(c => c.ExtractedAt != null).ToList() : [];

                    List<(BookCandidate Candidate, ResolvedBook Book)> resolved;
                    try
                    {
                        var extraction = pending.Count == 0 ? new BookExtraction([]) : await extractor.ExtractAsync(post, pending, context, token);
                        if (extraction.Usage is { } usage) await SaveUsageAsync(usage);
                        // The resolver's throttle bounds Open Library traffic across all posts.
                        var lookups = await Task.WhenAll(extraction.Candidates.Select(async c => (Candidate: c, Book: await resolver.ResolveAsync(c, token))));
                        resolved = lookups.Where(x => x.Book is not null).Select(x => (x.Candidate, Book: x.Book!)).ToList();
                    }
                    // A rejected key or exhausted account fails every post alike: stop instead of
                    // "succeeding" with nothing extracted.
                    catch (Exception ex) when (IsAccountError(ex))
                    {
                        logger.LogCritical("{Extractor} rejected the request ({Error}); check the API key and account. Stopping.",
                            extractor.Name, ex.Message);
                        throw;
                    }
                    // HttpClient timeouts surface as TaskCanceledException; only a real cancellation stops the run.
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        logger.LogError("Extraction failed for post {PostId}, will retry next run: {Error}", postId, ex.Message);
                        return;
                    }

                    // Book rows are shared across posts; serialize writes to avoid duplicate inserts.
                    await bookLock.WaitAsync(token);
                    try
                    {
                        await using var db = dbFactory();
                        // Recommendations and the comments' ExtractedAt change together, or an interrupted
                        // run would extract the same comments again on top of their saved results.
                        await using var tx = await db.Database.BeginTransactionAsync(token);
                        if (!incremental)
                        {
                            await db.Recommendations.Where(r => r.PostId == postId).ExecuteDeleteAsync(token);
                            existing.Clear();
                        }
                        var seen = new HashSet<(int, string)>();
                        foreach (var (c, rb) in resolved)
                        {
                            var book = await UpsertBookAsync(db, rb, token);
                            if (existing.Contains((book.Id, c.CommentId)) || !seen.Add((book.Id, c.CommentId))) continue;
                            db.Recommendations.Add(new Recommendation
                            {
                                PostId = postId,
                                BookId = book.Id,
                                CommentId = c.CommentId,
                                MentionText = c.MentionText.Length > 300 ? c.MentionText[..300] : c.MentionText,
                                Confidence = rb.Confidence,
                                Extractor = c.Kind == MentionKind.Llm ? extractor.Name : $"{extractor.Name}:{c.Kind}",
                            });
                        }
                        var now = DateTimeOffset.UtcNow;
                        var pendingIds = pending.Select(c => c.Id).ToList();
                        await db.Comments.Where(c => c.PostId == postId && pendingIds.Contains(c.Id))
                            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ExtractedAt, now), token);
                        var tracked = await db.Posts.FirstAsync(p => p.Id == postId, token);
                        tracked.ExtractedAt = now;
                        tracked.ExtractedWith = extractor.Name;
                        await db.SaveChangesAsync(token);
                        await tx.CommitAsync(token);
                        Interlocked.Add(ref total, seen.Count);
                        var n = Interlocked.Increment(ref done);
                        if (n % 10 == 0 || n == 1)
                        {
                            await cache.FlushAsync(db, token);
                            logger.LogInformation("Extract: {Done}/{Count} posts, {Total} recommendations", n, postIds.Count, total);
                        }
                    }
                    finally
                    {
                        bookLock.Release();
                    }
                });
        }
        finally
        {
            // Keep paid-for lookups even when the run is cancelled.
            await using var db = dbFactory();
            await cache.FlushAsync(db, CancellationToken.None);
        }
        logger.LogInformation("Extract: {Total} recommendations across {Count} posts", total, postIds.Count);
        if (calls.Count > 0)
        {
            logger.LogInformation("Extract: {Calls} model calls, {Input:N0} input tokens ({Cached:N0} cached), {Output:N0} output tokens, about ${Cost:0.00}",
                calls.Count, calls.Sum(c => (long)c.InputTokens), calls.Sum(c => (long)c.CachedInputTokens),
                calls.Sum(c => (long)c.OutputTokens), calls.Sum(c => c.CostUsd ?? 0));
        }
        return total;
    }

    /// <summary>Errors that no retry will fix: bad or revoked API key, no permission, no credit left.</summary>
    public static bool IsAccountError(Exception ex) => ex switch
    {
        Anthropic.Exceptions.AnthropicUnauthorizedException
            or Anthropic.Exceptions.AnthropicForbiddenException
            or Anthropic.Exceptions.AnthropicPaymentRequiredException => true,
        System.ClientModel.ClientResultException { Status: 401 or 403 } => true,
        System.ClientModel.ClientResultException { Status: 429 } e => e.Message.Contains("insufficient_quota"),
        _ => false,
    };

    /// <summary>
    /// Folds books that share a <see cref="TextNormalizer.TitleKey"/> (same main title and author
    /// surname, e.g. duplicate Open Library works) into the most recommended one. Also fills in
    /// TitleKey for books created before it existed.
    /// </summary>
    public async Task<int> MergeDuplicateBooksAsync(CancellationToken ct)
    {
        await using var db = dbFactory();
        foreach (var b in await db.Books.Where(b => b.TitleKey == null).ToListAsync(ct))
            b.TitleKey = TextNormalizer.TitleKey(b.Title, b.Author);
        await db.SaveChangesAsync(ct);

        var groups = await db.Books.Where(b => b.Recommendations.Any())
            .GroupBy(b => b.TitleKey).Where(g => g.Count() > 1).Select(g => g.Key).ToListAsync(ct);
        var merged = 0;
        foreach (var titleKey in groups)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var books = await db.Books.Where(b => b.TitleKey == titleKey)
                .OrderByDescending(b => b.Recommendations.Count()).ThenByDescending(b => b.CoverId != null).ThenBy(b => b.Id)
                .ToListAsync(ct);
            var keep = books[0];
            var taken = (await db.Recommendations.Where(r => r.BookId == keep.Id).Select(r => new { r.PostId, r.CommentId }).ToListAsync(ct))
                .Select(r => (r.PostId, r.CommentId)).ToHashSet();
            foreach (var dup in books.Skip(1))
            {
                foreach (var r in await db.Recommendations.Where(r => r.BookId == dup.Id).ToListAsync(ct))
                {
                    // The same comment may already point at the kept book.
                    if (taken.Add((r.PostId, r.CommentId))) r.BookId = keep.Id;
                    else db.Recommendations.Remove(r);
                }
                await db.SaveChangesAsync(ct);
                db.Books.Remove(dup);
                merged++;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (merged > 0) logger.LogInformation("Books: merged {Merged} duplicates", merged);
        return merged;
    }

    private static async Task<Book> UpsertBookAsync(VibLibDb db, ResolvedBook rb, CancellationToken ct)
    {
        var key = rb.OpenLibraryKey is not null ? $"ol:{rb.OpenLibraryKey}" : TextNormalizer.BookKey(rb.Title, rb.Author);
        var titleKey = TextNormalizer.TitleKey(rb.Title, rb.Author);
        // Same catalog work, or another work (or an unmatched mention) of the same title by the same author.
        var book = db.Books.Local.FirstOrDefault(b => b.NormalizedKey == key || b.TitleKey == titleKey)
                   ?? await db.Books.FirstOrDefaultAsync(b => b.NormalizedKey == key, ct)
                   ?? await db.Books.Where(b => b.TitleKey == titleKey)
                       .OrderByDescending(b => b.Recommendations.Count()).FirstOrDefaultAsync(ct);
        if (book is not null) return book;

        book = new Book
        {
            Title = rb.Title,
            Author = rb.Author,
            NormalizedKey = key,
            TitleKey = titleKey,
            OpenLibraryKey = rb.OpenLibraryKey,
            CoverId = rb.CoverId,
            FirstPublishYear = rb.FirstPublishYear,
        };
        db.Books.Add(book);
        await db.SaveChangesAsync(ct);
        return book;
    }
}
