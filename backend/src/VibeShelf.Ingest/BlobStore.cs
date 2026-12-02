using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;
using VibeShelf.Core;

namespace VibeShelf.Ingest;

/// <summary>
/// The public Azure blob container the site's images are served from, written with a container SAS
/// URL (AZURE_BLOB_SAS_URL). Layout: images/, thumbs/ and covers/, named as in the data directory.
/// </summary>
public sealed class BlobStore(BlobContainerClient container, ILogger logger)
{
    public const string SasVariable = "AZURE_BLOB_SAS_URL";
    /// <summary>File names never change (a re-encode gets a new name), so browsers may keep them for good.</summary>
    private const string CacheControl = "public, max-age=31536000, immutable";
    private const int Parallelism = 16;

    public static BlobStore? FromEnvironment(ILogger logger) =>
        Environment.GetEnvironmentVariable(SasVariable) is { Length: > 0 } url
            ? new BlobStore(new BlobContainerClient(new Uri(url)), logger)
            : null;

    public static IEnumerable<(string Local, string Folder)> Folders(DataPaths paths) =>
        [(paths.Images, "images"), (paths.Thumbs, "thumbs"), (paths.Covers, "covers")];

    /// <summary>File names already in <paramref name="folder"/>.</summary>
    public async Task<HashSet<string>> NamesAsync(string folder, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, folder + "/", ct))
            names.Add(blob.Name[(folder.Length + 1)..]);
        return names;
    }

    public async Task UploadAsync(string folder, string file, byte[] content, CancellationToken ct)
    {
        // Hot tier per blob: the account defaults to Cool, which charges more for every read.
        await container.GetBlobClient($"{folder}/{file}").UploadAsync(BinaryData.FromBytes(content), new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = ContentType(file), CacheControl = CacheControl },
            AccessTier = AccessTier.Hot,
        }, ct);
    }

    /// <summary>
    /// Uploads images, thumbnails and covers the container doesn't have yet. Safe while the site is
    /// up: the live database doesn't reference them until the database itself is pushed.
    /// </summary>
    public async Task PushMissingAsync(DataPaths paths, CancellationToken ct)
    {
        foreach (var (local, folder) in Folders(paths))
        {
            if (!Directory.Exists(local)) continue;
            var existing = await NamesAsync(folder, ct);
            var missing = Directory.EnumerateFiles(local).Select(Path.GetFileName).OfType<string>()
                .Where(f => !f.EndsWith(".tmp") && !existing.Contains(f)).ToArray();
            logger.LogInformation("Uploading {Count} new {Kind} to blob storage", missing.Length, folder);
            if (missing.Length == 0) continue;

            var done = 0;
            await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = ct },
                async (file, token) =>
                {
                    await UploadAsync(folder, file, await File.ReadAllBytesAsync(Path.Combine(local, file), token), token);
                    if (Interlocked.Increment(ref done) % 500 == 0) logger.LogInformation("  {Done}/{Count} {Kind}", done, missing.Length, folder);
                });
            logger.LogInformation("Uploaded {Count} {Kind}", done, folder);
        }
    }

    private static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream",
    };
}
