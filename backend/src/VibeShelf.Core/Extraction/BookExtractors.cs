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
