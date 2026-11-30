using Microsoft.Extensions.Logging;
using OpenAI.Chat;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Same job as <see cref="ClaudeBookExtractor"/>, using OpenAI Chat Completions with a strict JSON
/// schema (the SDK's Responses API is still marked experimental). Enabled when OPENAI_API_KEY is set.
/// </summary>
public class OpenAiBookExtractor(ChatClient client, string model, ILogger<OpenAiBookExtractor> logger) : IBookExtractor
{
    /// <summary>OpenAI's model for focused, high-volume tasks; plenty for pulling titles out of a thread.</summary>
    public const string DefaultModel = "gpt-6-luna";

    public string Name => $"openai:{model}";

    private static readonly ChatCompletionOptions Options = new()
    {
        ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat(
            "book_suggestions", BinaryData.FromString(LlmExtraction.SchemaJson), jsonSchemaIsStrict: true),
        // Hidden reasoning is billed as output (5x the input price) and the model's default is
        // "medium"; listing titles needs little of it. The SDK still flags this property as
        // experimental, so this is the one place that opts in.
#pragma warning disable OPENAI001
        ReasoningEffortLevel = ChatReasoningEffortLevel.Low,
#pragma warning restore OPENAI001
        MaxOutputTokenCount = 16000,
        // Threads are public Reddit data, but there's no reason to keep them on OpenAI's side.
        StoredOutputEnabled = false,
    };

    public async Task<BookExtraction> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct)
    {
        var relevant = LlmExtraction.RelevantComments(comments);
        if (relevant.Count == 0) return new BookExtraction([]);

        ChatCompletion completion = await client.CompleteChatAsync(
            [new SystemChatMessage(LlmExtraction.SystemPrompt), new UserChatMessage(LlmExtraction.BuildPrompt(post, relevant, context))],
            Options, ct);
        var usage = LlmPricing.Usage(post.Id, completion.Model, completion.Usage.InputTokenCount,
            completion.Usage.InputTokenDetails?.CachedTokenCount ?? 0, completion.Usage.OutputTokenCount);

        if (completion.FinishReason != ChatFinishReason.Stop || completion.Refusal is { Length: > 0 })
        {
            logger.LogWarning("OpenAI stopped with {Reason} for post {PostId}; no books extracted {Refusal}",
                completion.FinishReason, post.Id, completion.Refusal);
            return new BookExtraction([], usage);
        }

        return new BookExtraction(LlmExtraction.Parse(string.Concat(completion.Content.Select(p => p.Text)), relevant), usage);
    }
}
