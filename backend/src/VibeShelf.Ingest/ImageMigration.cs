using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VibeShelf.Core;
using VibeShelf.Core.Data;

namespace VibeShelf.Ingest;

/// <summary>
/// One-off move of the images stored before WebP and blob storage: re-encodes every post image and
/// cover that isn't WebP yet, makes its thumbnail, uploads both and points the database at the new
/// name. Works on a pulled copy of the live data; the site switches over when that database is
/// pushed. Safe to stop and re-run: it saves every batch and only picks up what isn't converted.
///
/// Images missing from both this machine and the live site are cleared (no file, no error), so the
/// next ingest downloads them again from Reddit.
/// </summary>
public sealed class ImageMigration(Func<VibeShelfDb> dbFactory, DataPaths paths, BlobStore blobs, HttpClient http, string? siteUrl, ILogger logger)
{
    private const int BatchSize = 400;
    /// <summary>Where the replaced originals go, so nothing is lost and they aren't uploaded again.</summary>
    private string Originals(string kind) => Directory.CreateDirectory(Path.Combine(paths.Root, "originals", kind)).FullName;

    public async Task RunAsync(int concurrency, CancellationToken ct)
    {
        Directory.CreateDirectory(paths.Images);
        Directory.CreateDirectory(paths.Thumbs);
        Directory.CreateDirectory(paths.Covers);
        await MigrateImagesAsync(concurrency, ct);
        await MigrateCoversAsync(concurrency, ct);
    }

    private async Task MigrateImagesAsync(int concurrency, CancellationToken ct)
    {
        List<(int Id, string File)> todo;
        await using (var db = dbFactory())
        {
            todo = (await db.PostImages.Where(i => i.LocalFile != null && !i.LocalFile.EndsWith(".webp"))
                    .Select(i => new { i.Id, i.LocalFile }).ToListAsync(ct))
                .Select(i => (i.Id, i.LocalFile!)).ToList();
        }
        logger.LogInformation("Images: {Count} to convert", todo.Count);

        int converted = 0, cleared = 0;
        long before = 0, after = 0;
        foreach (var batch in todo.Chunk(BatchSize))
        {
            var results = new ConcurrentDictionary<int, (string? File, int Width, int Height)>();
            await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
                async (item, token) =>
                {
                    // Converted by an earlier run whose database was then replaced by a fresh pull. The
                    // local copy is written only after both uploads, so it is in blob storage too.
                    var webpName = Path.GetFileNameWithoutExtension(item.File) + ".webp";
                    var done = Path.Combine(paths.Images, webpName);
                    if (File.Exists(done) && File.Exists(Path.Combine(paths.Thumbs, webpName)))
                    {
                        using var codec = SkiaSharp.SKCodec.Create(done);
                        results[item.Id] = (webpName, codec?.Info.Width ?? 0, codec?.Info.Height ?? 0);
                        return;
                    }
                    var original = await ReadAsync(paths.Images, "images", item.File, token);
                    if (original is null || ImageEncoder.Encode(original) is not { } encoded)
                    {
                        logger.LogWarning("Image {File}: {Why}; the next ingest downloads it again", item.File, original is null ? "not found" : "not readable");
                        results[item.Id] = (null, 0, 0);
                        return;
                    }
                    var file = Path.GetFileNameWithoutExtension(item.File) + encoded.Extension;
                    var thumb = DataPaths.ThumbFile(file);
                    await blobs.UploadAsync("thumbs", thumb, encoded.Thumb, token);
                    await blobs.UploadAsync("images", file, encoded.Full, token);
                    await DataPaths.WriteAtomicAsync(Path.Combine(paths.Thumbs, thumb), encoded.Thumb, token);
                    if (file != item.File)
                    {
                        await DataPaths.WriteAtomicAsync(Path.Combine(paths.Images, file), encoded.Full, token);
                        MoveToOriginals(Path.Combine(paths.Images, item.File), "images");
                    }
                    Interlocked.Add(ref before, original.Length);
                    Interlocked.Add(ref after, encoded.Full.Length);
                    results[item.Id] = (file, encoded.Width, encoded.Height);
                });

            await using (var db = dbFactory())
            {
                var ids = results.Keys.ToList();
                foreach (var img in await db.PostImages.AsTracking().Where(i => ids.Contains(i.Id)).ToListAsync(ct))
                {
                    var (file, width, height) = results[img.Id];
                    if (file is null)
                    {
                        img.LocalFile = null;
                        img.DownloadedAt = null;
                        img.DownloadError = null;
                        cleared++;
                        continue;
                    }
                    img.LocalFile = file;
                    img.Width ??= width;
                    img.Height ??= height;
                    converted++;
                }
                await db.SaveChangesAsync(ct);
            }
            logger.LogInformation("  images: {Done}/{Count} ({Before:N0} MB -> {After:N0} MB so far)",
                converted + cleared, todo.Count, before / 1048576.0, after / 1048576.0);
        }
        logger.LogInformation("Images: {Converted} converted, {Cleared} left for the next ingest to download again", converted, cleared);
    }

    private async Task MigrateCoversAsync(int concurrency, CancellationToken ct)
    {
        List<long> cached;
        await using (var db = dbFactory())
        {
            cached = await db.Books.Where(b => b.CoverId != null && b.CoverCachedAt != null)
                .Select(b => b.CoverId!.Value).Distinct().ToListAsync(ct);
        }
        var uploaded = await blobs.NamesAsync("covers", ct);
        var todo = cached.Where(id => !uploaded.Contains(DataPaths.CoverFile(id))).ToList();
        logger.LogInformation("Covers: {Count} to convert", todo.Count);

        var lost = new ConcurrentBag<long>();
        var converted = 0;
        await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
            async (coverId, token) =>
            {
                var webpPath = Path.Combine(paths.Covers, DataPaths.CoverFile(coverId));
                byte[]? webp = File.Exists(webpPath) ? await File.ReadAllBytesAsync(webpPath, token) : null;
                if (webp is null)
                {
                    var jpg = $"{coverId}-M.jpg";
                    var original = await ReadAsync(paths.Covers, "covers", jpg, token);
                    webp = original is null ? null : ImageEncoder.EncodeStill(original);
                    if (webp is null)
                    {
                        lost.Add(coverId);
                        return;
                    }
                    await DataPaths.WriteAtomicAsync(webpPath, webp, token);
                    MoveToOriginals(Path.Combine(paths.Covers, jpg), "covers");
                }
                await blobs.UploadAsync("covers", DataPaths.CoverFile(coverId), webp, token);
                Interlocked.Increment(ref converted);
            });

        // No copy anywhere: let the covers stage fetch it from Open Library again.
        var gone = lost.ToHashSet();
        if (gone.Count > 0)
        {
            await using var db = dbFactory();
            await db.Books.Where(b => b.CoverId != null && gone.Contains(b.CoverId.Value))
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.CoverCachedAt, (DateTimeOffset?)null), ct);
        }
        logger.LogInformation("Covers: {Converted} converted, {Lost} left for the covers stage to fetch again", converted, gone.Count);
    }

    /// <summary>The file from this machine's data directory, else from the live site, else null.</summary>
    private async Task<byte[]?> ReadAsync(string localDir, string urlFolder, string file, CancellationToken ct)
    {
        var local = Path.Combine(localDir, file);
        if (File.Exists(local)) return await File.ReadAllBytesAsync(local, ct);
        var moved = Path.Combine(paths.Root, "originals", urlFolder, file);
        if (File.Exists(moved)) return await File.ReadAllBytesAsync(moved, ct);
        if (siteUrl is null) return null;
        try
        {
            using var response = await http.GetAsync($"{siteUrl.TrimEnd('/')}/{urlFolder}/{Uri.EscapeDataString(file)}", ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Fetching {File} from the live site failed: {Error}", file, ex.Message);
            return null;
        }
    }

    private void MoveToOriginals(string path, string kind)
    {
        if (File.Exists(path)) File.Move(path, Path.Combine(Originals(kind), Path.GetFileName(path)), overwrite: true);
    }
}
