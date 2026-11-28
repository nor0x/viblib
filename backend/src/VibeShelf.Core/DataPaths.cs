namespace VibeShelf.Core;

/// <summary>Where the SQLite database and downloaded images live. Shared by the ingest CLI and the API.</summary>
public record DataPaths(string Root)
{
    public string Database => Path.Combine(Root, "vibeshelf.db");
    public string Images => Path.Combine(Root, "images");
    public string Covers => Path.Combine(Root, "covers");

    /// <summary>File name of a cached Open Library cover (medium size).</summary>
    public static string CoverFile(long coverId) => $"{coverId}-M.jpg";

    public const string UserAgent = "VibeShelf/0.1 (r/BooksThatFeelLikeThis archive)";

    /// <summary>
    /// <c>VIBESHELF_DATA</c> if set, otherwise <c>data/</c> next to the <c>backend/</c> folder,
    /// so the CLI and API agree no matter which directory they're started from.
    /// </summary>
    public static DataPaths Resolve(string? configured = null)
    {
        var root = configured ?? Environment.GetEnvironmentVariable("VIBESHELF_DATA");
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
