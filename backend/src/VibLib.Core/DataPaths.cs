namespace VibLib.Core;

/// <summary>Where the SQLite database and downloaded images live. Shared by the ingest CLI and the API.</summary>
public record DataPaths(string Root)
{
    // Named from before the VibLib rename; the live site's database already has this name.
    public string Database => Path.Combine(Root, "vibeshelf.db");
    public string Images => Path.Combine(Root, "images");
    public string Covers => Path.Combine(Root, "covers");
    public string Thumbs => Path.Combine(Root, "thumbs");

    /// <summary>File name of a cached Open Library cover (medium size).</summary>
    public static string CoverFile(long coverId) => $"{coverId}-M.webp";

    /// <summary>File name of the moodboard thumbnail for a post image (always WebP, even for GIFs).</summary>
    public static string ThumbFile(string imageFile) => Path.ChangeExtension(imageFile, ".webp");

    /// <summary>
    /// Writes under a temporary name and moves it into place, so a half-written file is never
    /// served or uploaded (uploads skip *.tmp).
    /// </summary>
    public static async Task WriteAtomicAsync(string path, byte[] bytes, CancellationToken ct)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temp, bytes, ct);
        File.Move(temp, path, overwrite: true);
    }

    public const string UserAgent = "VibLib/0.1 (r/BooksThatFeelLikeThis archive)";

    /// <summary>
    /// <c>VIBLIB_DATA</c> if set, otherwise <c>data/</c> next to the <c>backend/</c> folder,
    /// so the CLI and API agree no matter which directory they're started from.
    /// </summary>
    public static DataPaths Resolve(string? configured = null)
    {
        var root = configured ?? Environment.GetEnvironmentVariable("VIBLIB_DATA");
        if (string.IsNullOrWhiteSpace(root))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "backend")))
                dir = dir.Parent;
            root = Path.Combine(dir?.FullName ?? Directory.GetCurrentDirectory(), "data");
        }
        var full = Path.GetFullPath(root);
        Directory.CreateDirectory(full);
        return new DataPaths(full);
    }
}
