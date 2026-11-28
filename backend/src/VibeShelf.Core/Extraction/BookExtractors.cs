using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

public interface IBookExtractor
{
    string Name { get; }
    Task<IReadOnlyList<BookCandidate>> ExtractAsync(Post post, IReadOnlyList<Comment> comments, CancellationToken ct);
}

public class HeuristicBookExtractor : IBookExtractor
{
    public string Name => "heuristic";

    public Task<IReadOnlyList<BookCandidate>> ExtractAsync(Post post, IReadOnlyList<Comment> comments, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BookCandidate>>(comments
            .SelectMany(c => HeuristicCandidateExtractor.Extract(c.Id, c.Body, c.IsTopLevel))
            .ToList());
}

/// <summary>
/// Asks Claude to read a whole thread and list the books commenters suggest. Far better recall
/// than the heuristics on casual writing ("evelyn hugo is so dark green"). Enabled when
/// ANTHROPIC_API_KEY is set.
/// </summary>
public class ClaudeBookExtractor(AnthropicClient client, string model, ILogger<ClaudeBookExtractor> logger) : IBookExtractor
{
    public const string DefaultModel = "claude-opus-5-5";

    public string Name => $"claude:{model}";

    private const string SystemPrompt = """
        You read threads from r/BooksThatFeelLikeThis, where someone posts images with a mood or
        aesthetic and commenters suggest books that match it. List every book a commenter suggests
        or endorses as fitting the vibe, including ones written casually, in lowercase, with typos,
        or by a character or series name alone ("evelyn hugo" -> The Seven Husbands of Evelyn Hugo).
        Use the book's real, full title and author's name as published. Skip books mentioned only to
        say they do not fit, films, games, and TV shows with no book. When a comment names a series,
        give the first book. Reply with an empty list if there are no book suggestions.
        """;

    private static readonly Dictionary<string, JsonElement> Schema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new
        {
            books = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        comment_id = new { type = "string", description = "id of the comment that suggests the book" },
                        mention = new { type = "string", description = "the text as written in the comment" },
                        title = new { type = "string" },
                        author = new { type = new[] { "string", "null" } },
                    },
                    required = new[] { "comment_id", "mention", "title", "author" },
                    additionalProperties = false,
                },
            },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "books" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    public async Task<IReadOnlyList<BookCandidate>> ExtractAsync(Post post, IReadOnlyList<Comment> comments, CancellationToken ct)
    {
        var relevant = comments.Where(c => c.Author != "AutoModerator" && c.Body is not ("[deleted]" or "[removed]")).ToList();
        if (relevant.Count == 0) return [];

        var prompt = new StringBuilder();
        prompt.AppendLine($"Post title: {post.Title}");
        if (!string.IsNullOrWhiteSpace(post.SelfText)) prompt.AppendLine($"Post text: {post.SelfText}");
        prompt.AppendLine().AppendLine("Comments (id | parent | text):");
        foreach (var c in relevant)
            prompt.AppendLine($"[{c.Id} | {(c.IsTopLevel ? "post" : c.ParentId[3..])}] {c.Body.Replace('\n', ' ')}");

        var response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = model,
            MaxTokens = 16000,
            System = SystemPrompt,
            Messages = [new BetaUserMessageParam { Content = prompt.ToString() }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },
            // If a safety classifier declines, the server retries on a suitable fallback model.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        }, ct);

        if (response.StopReason == "refusal" || response.StopReason == "max_tokens")
        {
            logger.LogWarning("Claude stopped with {Reason} for post {PostId}; no books extracted", response.StopReason, post.Id);
            return [];
        }

        var json = string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        var parsed = JsonSerializer.Deserialize<ExtractionResult>(json, JsonOptions);
        var ids = relevant.Select(c => c.Id).ToHashSet();
        return (parsed?.Books ?? [])
            .Where(b => ids.Contains(b.CommentId) && !string.IsNullOrWhiteSpace(b.Title))
            .Select(b => new BookCandidate(b.CommentId, b.Title.Trim(), b.Author?.Trim(), MentionKind.Llm, b.Mention))
            .ToList();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private record ExtractionResult(List<ExtractedBook> Books);

    private record ExtractedBook(string CommentId, string Mention, string Title, string? Author);
}
