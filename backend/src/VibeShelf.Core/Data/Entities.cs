namespace VibeShelf.Core.Data;

/// <summary>A "vibe" submission: one or more images asking for books that feel like them.</summary>
public class Post
{
    /// <summary>Reddit base36 id, e.g. "1lnx20c".</summary>
    public required string Id { get; set; }
    public required string Title { get; set; }
    public string? Author { get; set; }
    public string? Flair { get; set; }
    public string? SelfText { get; set; }
    public int Score { get; set; }
    public int NumComments { get; set; }
    public bool Over18 { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public required string Permalink { get; set; }

    public DateTimeOffset IngestedAt { get; set; }
    public DateTimeOffset? CommentsFetchedAt { get; set; }
    public DateTimeOffset? ExtractedAt { get; set; }
    public string? ExtractedWith { get; set; }

    public List<PostImage> Images { get; set; } = [];
    public List<Comment> Comments { get; set; } = [];
    public List<Recommendation> Recommendations { get; set; } = [];
}

public class PostImage
{
    public int Id { get; set; }
    public required string PostId { get; set; }
    public Post? Post { get; set; }
    public int Position { get; set; }
    /// <summary>Reddit media id (gallery) or file name (single image posts).</summary>
    public required string MediaId { get; set; }
    /// <summary>Original full-resolution image on i.redd.it.</summary>
    public required string SourceUrl { get; set; }
    /// <summary>Reddit-resized preview (≤1080px wide) used for download when available.</summary>
    public string? PreviewUrl { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Caption { get; set; }
    /// <summary>File name inside the image store once downloaded.</summary>
    public string? LocalFile { get; set; }
    public DateTimeOffset? DownloadedAt { get; set; }
    public string? DownloadError { get; set; }
}

public class Comment
{
    /// <summary>Reddit base36 id without the t1_ prefix.</summary>
    public required string Id { get; set; }
    public required string PostId { get; set; }
    public Post? Post { get; set; }
    /// <summary>Full name of the parent (t3_… for top level, t1_… for replies).</summary>
    public required string ParentId { get; set; }
    public string? Author { get; set; }
    public required string Body { get; set; }
    public int Score { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    /// <summary>When book extraction last covered this comment; new comments are extracted incrementally.</summary>
    public DateTimeOffset? ExtractedAt { get; set; }

    public bool IsTopLevel => ParentId.StartsWith("t3_", StringComparison.Ordinal);
}

public class Book
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public string? Author { get; set; }
    /// <summary>Normalized "title|author" used to dedupe books that were not matched in Open Library.</summary>
    public required string NormalizedKey { get; set; }
    /// <summary>Main title + author surname (<see cref="Extraction.TextNormalizer.TitleKey"/>), to fold duplicate catalog works.</summary>
    public string? TitleKey { get; set; }
    /// <summary>Open Library work key, e.g. "/works/OL45804W".</summary>
    public string? OpenLibraryKey { get; set; }
    public long? CoverId { get; set; }
    public int? FirstPublishYear { get; set; }
    /// <summary>When the cover was saved to the data directory's covers/ folder.</summary>
    public DateTimeOffset? CoverCachedAt { get; set; }

    public List<Recommendation> Recommendations { get; set; } = [];
}

/// <summary>One comment recommending one book for one post.</summary>
public class Recommendation
{
    public int Id { get; set; }
    public required string PostId { get; set; }
    public Post? Post { get; set; }
    public int BookId { get; set; }
    public Book? Book { get; set; }
    public required string CommentId { get; set; }
    public Comment? Comment { get; set; }
    /// <summary>Text as written in the comment.</summary>
    public required string MentionText { get; set; }
    public double Confidence { get; set; }
    public required string Extractor { get; set; }
}

/// <summary>Cache of Open Library lookups so re-running extraction is cheap and polite.</summary>
public class BookLookup
{
    /// <summary>Normalized query key.</summary>
    public required string Key { get; set; }
    /// <summary>Serialized best match, or null when Open Library had nothing usable.</summary>
    public string? ResultJson { get; set; }
    public DateTimeOffset LookedUpAt { get; set; }
}

/// <summary>One language-model call made while extracting books, as reported by the API.</summary>
public class LlmUsage
{
    public int Id { get; set; }
    /// <summary>The thread that was read.</summary>
    public required string PostId { get; set; }
    /// <summary>Model the API says answered, e.g. "gpt-6-luna-2026-09-22".</summary>
    public required string Model { get; set; }
    /// <summary>All prompt tokens, cached ones included.</summary>
    public int InputTokens { get; set; }
    public int CachedInputTokens { get; set; }
    /// <summary>Completion tokens, hidden reasoning included.</summary>
    public int OutputTokens { get; set; }
    /// <summary>Estimated at list price when the call was made; null for models without a known price.</summary>
    public double? CostUsd { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
