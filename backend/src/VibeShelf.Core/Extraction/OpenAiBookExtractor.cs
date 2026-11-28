using Microsoft.Extensions.Logging;
using OpenAI.Chat;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Same job as <see cref="ClaudeBookExtractor"/>, using OpenAI Chat Completions with a strict JSON
/// schema. Only the SDK's stable surface is used: its Responses API and reasoning-effort setting are
/// still marked experimental, so the model runs at its default effort. Enabled when OPENAI_API_KEY is set.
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
        MaxOutputTokenCount = 16000,
        // Threads are public Reddit data, but there's no reason to keep them on OpenAI's side.
        StoredOutputEnabled = false,
    };

    public async Task<IReadOnlyList<BookCandidate>> ExtractAsync(Post post, IReadOnlyList<Comment> comments, CancellationToken ct)
    {
        var relevant = LlmExtraction.RelevantComments(comments);
        if (relevant.Count == 0) return [];

        ChatCompletion completion = await client.CompleteChatAsync(
            [new SystemChatMessage(LlmExtraction.SystemPrompt), new UserChatMessage(LlmExtraction.BuildPrompt(post, relevant))],
            Options, ct);

        if (completion.FinishReason != ChatFinishReason.Stop || completion.Refusal is { Length: > 0 })
        {
            logger.LogWarning("OpenAI stopped with {Reason} for post {PostId}; no books extracted {Refusal}",
                completion.FinishReason, post.Id, completion.Refusal);
            return [];
        }

        return LlmExtraction.Parse(string.Concat(completion.Content.Select(p => p.Text)), relevant);
    }
}
