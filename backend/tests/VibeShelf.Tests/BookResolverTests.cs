using VibeShelf.Core.Extraction;

namespace VibeShelf.Tests;

public class BookResolverTests
{
    private static OpenLibraryWork Work(string title, string author, int readingLog, int editions = 1) =>
        new($"/works/{title.GetHashCode():X}", title, [author], 2000, null, editions, readingLog);

    [Fact]
    public void Prefers_the_most_read_of_equal_title_matches()
    {
        var c = new BookCandidate("c", "Rebecca", null, MentionKind.ShortLine, "Rebecca");
        var best = BookResolver.Best(c, [Work("Rebecca", "Someone Else", 120), Work("Rebecca", "Daphne du Maurier", 4000)],
            minTitle: 0.92, requireAuthor: false, minReadingLog: 25);
        Assert.Equal("Daphne du Maurier", best?.Authors[0]);
    }

    [Fact]
    public void Requires_author_surname_for_title_by_author()
    {
        var c = new BookCandidate("c", "Nightingale", "Catherine Arden", MentionKind.TitleByAuthor, "");
        Assert.Null(BookResolver.Best(c, [Work("The Nightingale", "Kristin Hannah", 5000)], 0.8, requireAuthor: true, 0));
        var c2 = c with { Title = "The bear and the Nightingale" };
        Assert.NotNull(BookResolver.Best(c2, [Work("The Bear and the Nightingale", "Katherine Arden", 900)], 0.8, true, 0));
    }

    [Fact]
    public void Rejects_obscure_matches_for_weak_evidence()
    {
        var c = new BookCandidate("c", "Commenting so I can come back", null, MentionKind.ShortLine, "");
        Assert.Null(BookResolver.Best(c, [Work("Commenting So I Can Come Back", "Nobody", 2)], 0.92, false, 25));
    }

    [Fact]
    public async Task Bare_author_names_are_not_titles()
    {
        var cache = new BookLookupCache();
        cache.Set("it|", [Work("It", "Stephen King", 5000)]);
        var resolver = new BookResolver(null!, cache);
        var c = new BookCandidate("c", "Stephen King", null, MentionKind.TitleCaseRun, "Stephen King");
        Assert.Null(await resolver.ResolveAsync(c, CancellationToken.None));
    }

    [Theory]
    [InlineData("Behind her eyes", "Behind Her Eyes")]
    [InlineData("the wild places", "The Wild Places")]
    [InlineData("Daisy Jones & The Six", "Daisy Jones & The Six")]
    [InlineData("One Flew Over the Cuckoo's Nest", "One Flew Over the Cuckoo's Nest")]
    [InlineData("A tale of two cities", "A Tale of Two Cities")]
    [InlineData("The CIDER HOUSE RULES", "The Cider House Rules")]
    public void Title_cases_lowercase_catalog_titles(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.DisplayTitle(input));
}
