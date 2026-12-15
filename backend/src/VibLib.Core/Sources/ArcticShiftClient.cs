using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace VibLib.Core.Sources;

public record SourceImage(string MediaId, string SourceUrl, string? PreviewUrl, int? Width, int? Height, string? Caption);

public record SourcePost(
    string Id,
    string Title,
    string? Author,
    string? Flair,
    string? SelfText,
    int Score,
    int NumComments,
    bool Over18,
    DateTimeOffset CreatedUtc,
    string Permalink,
    bool IsRemoved,
    IReadOnlyList<SourceImage> Images);

public record SourceComment(string Id, string ParentId, string? Author, string Body, int Score, DateTimeOffset CreatedUtc);

/// <summary>
/// Reads subreddit history from the Arctic Shift Reddit archive
/// (https://github.com/ArthurHeitmann/arctic_shift). Reddit's own JSON API blocks most
/// unauthenticated server traffic, while Arctic Shift mirrors posts and comments with
/// near-current scores and no key.
/// </summary>
public class ArcticShiftClient(HttpClient http, ILogger<ArcticShiftClient> logger, TimeSpan? firstRetryDelay = null)
{
    public const string BaseUrl = "https://arctic-shift.photon-reddit.com";

    private const int MaxAttempts = 7;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);
    private readonly TimeSpan _firstRetryDelay = firstRetryDelay ?? TimeSpan.FromSeconds(2);

    /// <summary>Pages through posts in ascending creation order.</summary>
    public async IAsyncEnumerable<SourcePost> GetPostsAsync(
        string subreddit,
        DateTimeOffset after,
        DateTimeOffset before,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var cursor = after;
        while (cursor < before)
        {
            var url = $"{BaseUrl}/api/posts/search?subreddit={Uri.EscapeDataString(subreddit)}" +
                      $"&after={cursor.ToUnixTimeSeconds()}&before={before.ToUnixTimeSeconds()}&sort=asc&limit=100";
            using var doc = await GetJsonAsync(url, ct);
            var items = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
            if (items.Count == 0) yield break;

            foreach (var item in items) yield return ParsePost(item);

            var last = DateTimeOffset.FromUnixTimeSeconds(items[^1].GetProperty("created_utc").GetInt64());
            // Arctic Shift's "after" is exclusive at second resolution; posts sharing the
            // final second could be skipped, which is acceptable for this archive.
            if (last <= cursor) yield break;
            cursor = last;
        }
    }

    public async Task<IReadOnlyList<SourceComment>> GetCommentsAsync(string postId, CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/api/comments/tree?link_id=t3_{postId}&limit=9999&start_breadth=9999&start_depth=9999";
        using var doc = await GetJsonAsync(url, ct);
        var result = new List<SourceComment>();
        Flatten(doc.RootElement.GetProperty("data"), result);
        return result;
    }

    private static void Flatten(JsonElement nodes, List<SourceComment> into)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.GetProperty("kind").GetString() != "t1") continue;
            var d = node.GetProperty("data");
            var body = Str(d, "body") ?? "";
            into.Add(new SourceComment(
                Str(d, "id")!,
                Str(d, "parent_id") ?? "",
                Str(d, "author"),
                body,
                Int(d, "score"),
                DateTimeOffset.FromUnixTimeSeconds(Long(d, "created_utc"))));

            if (d.TryGetProperty("replies", out var replies) && replies.ValueKind == JsonValueKind.Object &&
                replies.TryGetProperty("data", out var listing) && listing.TryGetProperty("children", out var children))
            {
                Flatten(children, into);
            }
        }
    }

    internal static SourcePost ParsePost(JsonElement p)
    {
        var selfText = Str(p, "selftext");
        var author = Str(p, "author");
        var removedBy = Str(p, "removed_by_category");
        // Arctic Shift snapshots posts seconds after creation, when the sub's AutoModerator
        // still holds them ("automod_filtered") – those are later approved, so only treat
        // deletions and moderator removals as gone.
        var isRemoved = removedBy is "deleted" or "moderator" or "author" or "copyright_takedown"
                        || author == "[deleted]" && selfText == "[deleted]";

        return new SourcePost(
            Id: Str(p, "id")!,
            Title: WebUtility.HtmlDecode(Str(p, "title") ?? ""),
            Author: author,
            Flair: Str(p, "link_flair_text")?.Trim() is { Length: > 0 } f ? WebUtility.HtmlDecode(f) : null,
            SelfText: selfText is null or "" or "[removed]" or "[deleted]" ? null : selfText,
            Score: Int(p, "score"),
            NumComments: Int(p, "num_comments"),
            Over18: p.TryGetProperty("over_18", out var nsfw) && nsfw.ValueKind == JsonValueKind.True,
            CreatedUtc: DateTimeOffset.FromUnixTimeSeconds(Long(p, "created_utc")),
            Permalink: "https://www.reddit.com" + (Str(p, "permalink") ?? ""),
            IsRemoved: isRemoved,
            Images: ParseImages(p));
    }

    internal static IReadOnlyList<SourceImage> ParseImages(JsonElement p)
    {
        var images = new List<SourceImage>();

        // Gallery posts: gallery_data gives order + captions, media_metadata gives the files.
        if (p.TryGetProperty("gallery_data", out var gallery) && gallery.ValueKind == JsonValueKind.Object &&
            p.TryGetProperty("media_metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in gallery.GetProperty("items").EnumerateArray())
            {
                var mediaId = Str(item, "media_id");
                if (mediaId is null || !meta.TryGetProperty(mediaId, out var m)) continue;
                if (Str(m, "status") is { } status && status != "valid") continue;
                if (Str(m, "e") is { } kind && kind != "Image" && kind != "AnimatedImage") continue;

                var ext = Str(m, "m") switch
                {
                    "image/png" => "png",
                    "image/gif" => "gif",
                    "image/webp" => "webp",
                    _ => "jpg",
                };
                int? w = null, h = null;
                if (m.TryGetProperty("s", out var s))
                {
                    w = Int(s, "x");
                    h = Int(s, "y");
                }
                images.Add(new SourceImage(
                    mediaId,
                    $"https://i.redd.it/{mediaId}.{ext}",
                    BestPreview(m.TryGetProperty("p", out var previews) ? previews : default, "u", "x"),
                    w, h,
                    Str(item, "caption") is { Length: > 0 } c ? c : null));
            }
            return images;
        }

        // Single image posts.
        var url = Str(p, "url_overridden_by_dest") ?? Str(p, "url");
        if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Host == "i.redd.it" || uri.Host == "i.imgur.com") &&
            Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif")
        {
            int? w = null, h = null;
            string? preview = null;
            if (p.TryGetProperty("preview", out var pv) && pv.TryGetProperty("images", out var pvImages) &&
                pvImages.GetArrayLength() > 0)
            {
                var first = pvImages[0];
                if (first.TryGetProperty("source", out var src))
                {
                    w = Int(src, "width");
                    h = Int(src, "height");
                }
                preview = BestPreview(first.TryGetProperty("resolutions", out var res) ? res : default, "url", "width");
            }
            images.Add(new SourceImage(Path.GetFileNameWithoutExtension(uri.AbsolutePath), url, preview, w, h, null));
        }
        return images;
    }

    /// <summary>Largest Reddit-resized rendition that is at most 1080px wide.</summary>
    private static string? BestPreview(JsonElement list, string urlProp, string widthProp)
    {
        if (list.ValueKind != JsonValueKind.Array) return null;
        string? best = null;
        var bestWidth = 0;
        foreach (var r in list.EnumerateArray())
        {
            var w = Int(r, widthProp);
            if (w > bestWidth && w <= 1080 && Str(r, urlProp) is { } u)
            {
                best = WebUtility.HtmlDecode(u);
                bestWidth = w;
            }
        }
        // Tiny renditions look bad in a gallery; prefer the original then.
        return bestWidth >= 640 ? best : null;
    }

    /// <summary>
    /// GETs JSON, retrying rate limits, server errors and Arctic Shift's query timeouts with
    /// exponential backoff (2s doubling up to 1 min, about 2 min in total).
    /// </summary>
    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                {
                    // Arctic Shift answers an overloaded database with 422 {"error": "Timeout. Maybe slow down a bit"}.
                    var error = await ReadErrorAsync(response, ct);
                    var status = (int)response.StatusCode;
                    var transient = status is 429 or >= 500 || status == 422 && error?.Contains("Timeout", StringComparison.OrdinalIgnoreCase) == true;
                    throw new ArcticShiftException($"HTTP {status}{(error is null ? "" : $": {error}")}", response.StatusCode, transient);
                }
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                return await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 1024 }, ct);
            }
            catch (Exception ex) when (attempt < MaxAttempts && !ct.IsCancellationRequested && IsTransient(ex))
            {
                var delay = TimeSpan.FromTicks(Math.Min(_firstRetryDelay.Ticks << (attempt - 1), MaxRetryDelay.Ticks));
                logger.LogWarning("Arctic Shift request failed ({Error}); retrying in {Delay}s", ex.Message, delay.TotalSeconds);
                await Task.Delay(delay, ct);
            }
        }
    }

    /// <summary>Worth retrying: rate limits, server errors and timeouts, network failures, HttpClient timeouts.</summary>
    private static bool IsTransient(Exception ex) => ex switch
    {
        ArcticShiftException e => e.Transient,
        HttpRequestException or TaskCanceledException => true,
        _ => false,
    };

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            return Str(doc.RootElement, "error");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
}

/// <summary>A non-success answer from Arctic Shift; <see cref="Transient"/> ones are worth retrying later.</summary>
public class ArcticShiftException(string message, HttpStatusCode status, bool transient)
    : HttpRequestException(message, null, status)
{
    public bool Transient { get; } = transient;
}
