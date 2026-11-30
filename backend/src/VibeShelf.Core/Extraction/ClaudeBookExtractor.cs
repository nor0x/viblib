using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Logging;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Asks Claude to read a whole thread and list the books commenters suggest. Far better recall
/// than the heuristics on casual writing ("evelyn hugo is so dark green"). Enabled when
/// ANTHROPIC_API_KEY is set.
/// </summary>
public class ClaudeBookExtractor(AnthropicClient client, string model, ILogger<ClaudeBookExtractor> logger) : IBookExtractor
{
    public const string DefaultModel = "claude-opus-5-5";

    public string Name => $"claude:{model}";

    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(LlmExtraction.SchemaJson)!;

    public async Task<BookExtraction> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct)
    {
        var relevant = LlmExtraction.RelevantComments(comments);
        if (relevant.Count == 0) return new BookExtraction([]);

        var response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = model,
            MaxTokens = 16000,
            System = LlmExtraction.SystemPrompt,
            Messages = [new BetaUserMessageParam { Content = LlmExtraction.BuildPrompt(post, relevant, context) }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },
            // If a safety classifier declines, the server retries on a suitable fallback model.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        }, ct);
        // input_tokens excludes cache reads and writes; the total prompt is all three.
        var u = response.Usage;
        var usage = LlmPricing.Usage(post.Id, response.Model.Raw(),
            u.InputTokens + (u.CacheReadInputTokens ?? 0) + (u.CacheCreationInputTokens ?? 0), u.CacheReadInputTokens ?? 0, u.OutputTokens);

        if (response.StopReason == "refusal" || response.StopReason == "max_tokens")
        {
            logger.LogWarning("Claude stopped with {Reason} for post {PostId}; no books extracted", response.StopReason, post.Id);
            return new BookExtraction([], usage);
        }

        var json = string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        return new BookExtraction(LlmExtraction.Parse(json, relevant), usage);
    }
}
