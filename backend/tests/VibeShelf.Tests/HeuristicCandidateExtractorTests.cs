using VibeShelf.Core.Extraction;

namespace VibeShelf.Tests;

public class HeuristicCandidateExtractorTests
{
    private static IReadOnlyList<BookCandidate> Extract(string body, bool topLevel = true) =>
        HeuristicCandidateExtractor.Extract("c1", body, topLevel);

    [Theory]
    [InlineData("Between Two Fires by Christopher Buehlman", "Between Two Fires", "Christopher Buehlman")]
    [InlineData("Firestarter by Stephen King", "Firestarter", "Stephen King")]
    [InlineData("A little unorthodox, but I recommend The House in the Cerulean Sea by T.J. Klune.   It has", "The House in the Cerulean Sea", "T.J. Klune")]
    [InlineData("The bear and the Nightingale by Catherine Arden", "The bear and the Nightingale", "Catherine Arden")]
    [InlineData("Tomorrow and tomorrow and tomorrow by gabrielle zevin. They meet in hospital", "Tomorrow and tomorrow and tomorrow", "gabrielle zevin")]
    [InlineData("tangerine by christine mangan", "tangerine", "christine mangan")]
    [InlineData("The Rules of Magic - Alice Hoffman", "The Rules of Magic", "Alice Hoffman")]
    [InlineData("*The Snow Child* by Eowyn Ivey hits some of these", "The Snow Child", "Eowyn Ivey")]
    [InlineData("*Rebecca*, Daphne du Maurier", "Rebecca", "Daphne du Maurier")]
    [InlineData("Not sure, but Pride and Prejudice by Jane Austen.", "Pride and Prejudice", "Jane Austen")]
    public void Finds_title_by_author(string body, string title, string author)
    {
        var found = Extract(body).Where(c => c.Kind == MentionKind.TitleByAuthor).ToList();
        Assert.Contains(found, c => c.Title == title && c.Author == author);
    }

    [Fact]
    public void Finds_several_pairs_on_one_line()
    {
        var found = Extract("Woolgathering by Patti Smith, White Oleander by Janet Fitch!");
        Assert.Contains(found, c => c.Title == "Woolgathering" && c.Author == "Patti Smith");
        Assert.Contains(found, c => c.Title == "White Oleander" && c.Author == "Janet Fitch");
    }

    [Theory]
    [InlineData("Firestarter.", "Firestarter")]
    [InlineData("A clockwork orange", "A clockwork orange")]
    [InlineData("Yumi and the Nightmare Painter!", "Yumi and the Nightmare Painter")]
    public void Short_top_level_lines_are_candidates(string body, string title)
    {
        Assert.Contains(Extract(body), c => c.Kind == MentionKind.ShortLine && c.Title == title);
        Assert.DoesNotContain(Extract(body, topLevel: false), c => c.Kind == MentionKind.ShortLine);
    }

    [Theory]
    [InlineData("Me too!")]
    [InlineData("This def fits")]
    [InlineData("Yes please")]
    public void Chatter_is_ignored(string body) => Assert.Empty(Extract(body));

    [Theory]
    [InlineData("Makes me think of Fear and Loathing in Las Vegas, for some reason", "Fear and Loathing in Las Vegas")]
    [InlineData("A Psalm for the Wild Built feels like a ghibli movie", "A Psalm for the Wild Built")]
    [InlineData("Braiding Sweetgrass felt like this to me.", "Braiding Sweetgrass")]
    public void Title_case_runs_inside_sentences(string body, string title) =>
        Assert.Contains(Extract(body, topLevel: false), c => c.Kind == MentionKind.TitleCaseRun && c.Title == title);

    [Fact]
    public void Ignores_quotes_and_links()
    {
        var found = Extract("> Dune by Frank Herbert\n[Tales from Moominvalley](https://en.wikipedia.org/wiki/Tales) by Tove Jansson");
        Assert.DoesNotContain(found, c => c.Title == "Dune");
        Assert.Contains(found, c => c.Title == "Tales from Moominvalley" && c.Author == "Tove Jansson");
    }
}

public class HeuristicListTests
{
    [Fact]
    public void Lists_of_lowercase_phrases_are_not_titles()
    {
        var found = HeuristicCandidateExtractor.Extract("c", "Messy relationships, nature feels, folklore.", true);
        Assert.DoesNotContain(found, c => c.Title == "folklore");
    }

    [Fact]
    public void Lists_of_titles_are_split()
    {
        var found = HeuristicCandidateExtractor.Extract("c", "Rebecca, Jane Eyre, and Wuthering Heights", true);
        Assert.Contains(found, c => c.Title == "Jane Eyre");
        Assert.Contains(found, c => c.Title == "Wuthering Heights");
    }

    [Fact]
    public void Removed_comments_yield_nothing() => Assert.Empty(HeuristicCandidateExtractor.Extract("c", "[removed]", true));
}
