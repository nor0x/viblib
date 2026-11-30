using VibeShelf.Core.Data;

namespace VibeShelf.Core.Extraction;

public interface IBookExtractor
{
    string Name { get; }

    /// <summary>
    /// Finds book suggestions in <paramref name="comments"/>. <paramref name="context"/> holds comments
    /// of the same thread that were extracted before; they may help interpret replies but must not
    /// produce candidates themselves.
    /// </summary>
    Task<BookExtraction> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct);
}

/// <summary>The books an extractor found, and the language-model call it took (null for the heuristics).</summary>
public record BookExtraction(IReadOnlyList<BookCandidate> Candidates, LlmUsage? Usage = null);

public class HeuristicBookExtractor : IBookExtractor
{
    public string Name => "heuristic";

    // Each comment is read on its own, so earlier comments add nothing.
    public Task<BookExtraction> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct) =>
        Task.FromResult(new BookExtraction(comments
            .SelectMany(c => HeuristicCandidateExtractor.Extract(c.Id, c.Body, c.IsTopLevel))
            .ToList()));
}
