using System.Text;
using System.Text.Json;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Prompt, output schema and parsing shared by the language-model extractors, so Claude and
/// OpenAI read a thread the same way and their results are comparable.
/// </summary>
public static class LlmExtraction
{
    public const string SystemPrompt = """
        You read threads from r/BooksThatFeelLikeThis, where someone posts images with a mood or
        aesthetic and commenters suggest books that match it. List every book a commenter suggests
        or endorses as fitting the vibe, including ones written casually, in lowercase, with typos,
        or by a character or series name alone ("evelyn hugo" -> The Seven Husbands of Evelyn Hugo).
        Use the book's real, full title and author's name as published. Skip books mentioned only to
        say they do not fit, films, games, and TV shows with no book. When a comment names a series,
        give the first book. Reply with an empty list if there are no book suggestions.
        """;

    /// <summary>JSON schema of the reply. Strict-mode compatible: every property required, no extras.</summary>
    public const string SchemaJson = """
        {
          "type": "object",
          "properties": {
            "books": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "comment_id": { "type": "string", "description": "id of the comment that suggests the book" },
                  "mention": { "type": "string", "description": "the text as written in the comment" },
                  "title": { "type": "string" },
                  "author": { "type": ["string", "null"] }
                },
                "required": ["comment_id", "mention", "title", "author"],
                "additionalProperties": false
              }
            }
          },
          "required": ["books"],
          "additionalProperties": false
        }
        """;

    /// <summary>Comments worth sending: no bot notices, no deleted bodies.</summary>
    public static List<Comment> RelevantComments(IReadOnlyList<Comment> comments) =>
        comments.Where(c => c.Author != "AutoModerator" && c.Body is not ("[deleted]" or "[removed]")).ToList();

    /// <summary>
    /// The thread as one user message: post first, then one line per comment with its id and parent.
    /// On an incremental run only new comments are listed; the earlier comments they reply to come
    /// first as context, so "this!" under "The Night Circus" still makes sense.
    /// </summary>
    public static string BuildPrompt(Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment>? context = null)
    {
        var prompt = new StringBuilder();
        prompt.AppendLine($"Post title: {post.Title}");
        if (!string.IsNullOrWhiteSpace(post.SelfText)) prompt.AppendLine($"Post text: {Clean(post.SelfText)}");

        var parentIds = comments.Where(c => !c.IsTopLevel).Select(c => c.ParentId[3..]).ToHashSet();
        var parents = (context ?? []).Where(c => parentIds.Contains(c.Id)).ToList();
        if (parents.Count > 0)
        {
            prompt.AppendLine().AppendLine("Earlier comments, for context only (already processed, do not list their books):");
            foreach (var c in parents) prompt.AppendLine(Line(c));
        }

        prompt.AppendLine().AppendLine("Comments (id | parent | text):");
        foreach (var c in comments) prompt.AppendLine(Line(c));
        return prompt.ToString();

        static string Line(Comment c) => $"[{c.Id} | {(c.IsTopLevel ? "post" : c.ParentId[3..])}] {Clean(c.Body)}";
    }

    /// <summary>
    /// Same cleanup the heuristics use: drops quoted parent text ("> …") and link targets, which
    /// repeat what's already in the thread and cost tokens; then one line per comment.
    /// </summary>
    private static string Clean(string body) =>
        string.Join(' ', HeuristicCandidateExtractor.Preprocess(body).Split((char[])['\n', ' '], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Parses the model's JSON reply, dropping books attributed to comments that aren't in the thread.</summary>
    public static IReadOnlyList<BookCandidate> Parse(string json, IReadOnlyList<Comment> relevant)
    {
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
