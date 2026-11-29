using Microsoft.EntityFrameworkCore;
using VibeShelf.Core;
using VibeShelf.Core.Data;
using VibeShelf.Core.Search;

namespace VibeShelf.Tests;

public class SearchQueryTests
{
    [Theory]
    [InlineData("rain", "\"rain\"*")]
    [InlineData("books that feel like autumn", "\"autumn\"*")]
    [InlineData("rainy", "(\"rainy\"* OR \"rain\"*)")]
    [InlineData("dark academia", "\"dark\"* AND \"academia\"*")]
    [InlineData("Café Noir", "\"café\"* AND \"noir\"*")]
    public void Builds_safe_prefix_queries(string input, string expected) =>
        Assert.Equal(expected, SearchIndex.ToMatchQuery(input));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("books like this")]
    [InlineData("\"*()-:^")]
    public void Nothing_to_search_gives_null(string input) => Assert.Null(SearchIndex.ToMatchQuery(input));

    [Fact]
    public void User_input_cannot_inject_fts_syntax()
    {
        var q = SearchIndex.ToMatchQuery("title: NEAR(\"x\" y) OR -cozy*");
        // "or" is a filler word and dropped, so it can never act as an operator either.
        Assert.Equal("\"title\"* AND \"near\"* AND \"x\" AND \"y\" AND \"cozy\"*", q);
    }
}

/// <summary>Search against a real, migrated SQLite database (also proves FTS5 is available).</summary>
public sealed class SearchIndexTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vibeshelf-search").FullName;
    private VibeShelfDb NewDb() => new(VibeShelfDb.SqliteOptions(Path.Combine(_dir, "test.db")));

    public SearchIndexTests()
    {
        using var db = NewDb();
        db.Database.Migrate();
        Post P(string id, string title, string? self = null, string? flair = null) =>
            new() { Id = id, Title = title, SelfText = self, Flair = flair, Permalink = id };
        db.Posts.AddRange(
            P("p1", "Rainy day in a Paris bookshop"),
            P("p2", "Cozy cabin", self: "autumn leaves, tea and a fireplace", flair: "Cozy Vibes"),
            P("p3", "Spaceship loneliness", flair: "Sci-fi"),
            P("p4", "Storm over the sea", self: "it has been raining for days"));
        db.Books.AddRange(
            new Book { Id = 1, Title = "Piranesi", Author = "Susanna Clarke", NormalizedKey = "ol:1" },
            new Book { Id = 2, Title = "The Shining", Author = "Stephen King", NormalizedKey = "ol:2" },
            new Book { Id = 3, Title = "Unrecommended", Author = "Nobody", NormalizedKey = "ol:3" });
        db.Comments.Add(new Comment { Id = "c1", PostId = "p1", ParentId = "t3_p1", Body = "Piranesi!" });
        db.SaveChanges();
        db.Recommendations.AddRange(
            new Recommendation { PostId = "p1", BookId = 1, CommentId = "c1", MentionText = "Piranesi", Extractor = "t" },
            new Recommendation { PostId = "p1", BookId = 2, CommentId = "c1", MentionText = "x", Extractor = "t" });
        db.SaveChanges();
        SearchIndex.RebuildAsync(db).GetAwaiter().GetResult();
    }

    private async Task<List<string>> Posts(string q)
    {
        using var db = NewDb();
        return (await SearchIndex.SearchPostsAsync(db, q, 50)).Select(h => h.Id).ToList();
    }

    [Fact]
    public async Task Finds_vibes_by_mood_words_in_title_flair_and_description()
    {
        Assert.Equal(["p1", "p4"], (await Posts("rain")).Order().ToList());   // "Rainy", "raining"
        Assert.Equal(["p1", "p4"], (await Posts("rainy")).Order().ToList());  // -y also matches the noun
        Assert.Equal(["p2"], await Posts("books that feel like autumn"));
        Assert.Equal(["p2"], await Posts("cozy"));
        Assert.Equal(["p3"], await Posts("lonely"));                           // porter: lonely ~ loneliness
    }

    [Fact]
    public async Task Falls_back_to_any_word_when_all_words_find_nothing()
    {
        Assert.Equal(["p1", "p3"], (await Posts("rainy spaceship paris")).Order().ToList().Intersect(["p1", "p3"]).ToList());
    }

    [Fact]
    public async Task Finds_books_by_title_or_author_and_only_recommended_ones()
    {
        using var db = NewDb();
        Assert.Equal(["1"], (await SearchIndex.SearchBooksAsync(db, "piran", 10)).Select(h => h.Id));
        Assert.Equal(["2"], (await SearchIndex.SearchBooksAsync(db, "stephen king", 10)).Select(h => h.Id));
        Assert.Empty(await SearchIndex.SearchBooksAsync(db, "unrecommended", 10));
        // Every word must match a book; no "any word" fallback for titles.
        Assert.Empty(await SearchIndex.SearchBooksAsync(db, "piranesi king", 10));
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("'; DROP TABLE Posts; --")]
    [InlineData("NEAR(rain cozy)")]
    [InlineData("*")]
    public async Task Hostile_input_never_breaks_the_query(string q)
    {
        await Posts(q);
        using var db = NewDb();
        Assert.Equal(4, db.Posts.Count());
    }

    [Fact]
    public async Task Rebuild_picks_up_new_posts()
    {
        using (var db = NewDb())
        {
            db.Posts.Add(new Post { Id = "p5", Title = "Lighthouse keeper", Permalink = "p5" });
            db.SaveChanges();
            Assert.Empty(await SearchIndex.SearchPostsAsync(db, "lighthouse", 10));
            await SearchIndex.RebuildAsync(db);
        }
        Assert.Equal(["p5"], await Posts("lighthouse"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }
}
