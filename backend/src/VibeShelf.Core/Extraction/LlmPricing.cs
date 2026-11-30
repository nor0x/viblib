using System.Text.RegularExpressions;
using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Estimates what a language-model call cost at list price. Only the model the ingest runs with
/// (gpt-6-luna) is priced; calls to other models are recorded with their tokens and no cost.
/// </summary>
public static partial class LlmPricing
{
    // gpt-6-luna, standard tier, USD per million tokens (November 2026).
    public const double InputPerMillion = 0.10;
    public const double CachedInputPerMillion = 0.01;
    public const double OutputPerMillion = 0.50;

    public static LlmUsage Usage(string postId, string model, long inputTokens, long cachedInputTokens, long outputTokens) => new()
    {
        PostId = postId,
        Model = model,
        InputTokens = (int)inputTokens,
        CachedInputTokens = (int)cachedInputTokens,
        OutputTokens = (int)outputTokens,
        CostUsd = EstimateUsd(model, inputTokens, cachedInputTokens, outputTokens),
        CreatedAt = DateTimeOffset.UtcNow,
    };

    /// <param name="inputTokens">All prompt tokens, <paramref name="cachedInputTokens"/> included.</param>
    public static double? EstimateUsd(string model, long inputTokens, long cachedInputTokens, long outputTokens) =>
        Gpt6Luna().IsMatch(model)
            ? ((inputTokens - cachedInputTokens) * InputPerMillion + cachedInputTokens * CachedInputPerMillion
               + outputTokens * OutputPerMillion) / 1_000_000
            : null;

    // The API answers with the alias or a dated snapshot ("gpt-6-luna-2026-09-22"), never "gpt-6-luna-pro".
    [GeneratedRegex(@"^gpt-6-luna(-\d{4}-\d{2}-\d{2})?$")]
    private static partial Regex Gpt6Luna();
}
