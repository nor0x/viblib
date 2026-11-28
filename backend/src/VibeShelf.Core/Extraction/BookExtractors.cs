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
    Task<IReadOnlyList<BookCandidate>> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct);
}

public class HeuristicBookExtractor : IBookExtractor
{
    public string Name => "heuristic";

    // Each comment is read on its own, so earlier comments add nothing.
    public Task<IReadOnlyList<BookCandidate>> ExtractAsync(
        Post post, IReadOnlyList<Comment> comments, IReadOnlyList<Comment> context, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BookCandidate>>(comments
            .SelectMany(c => HeuristicCandidateExtractor.Extract(c.Id, c.Body, c.IsTopLevel))
            .ToList());
}
