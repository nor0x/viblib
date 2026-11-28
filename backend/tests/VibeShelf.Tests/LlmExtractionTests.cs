using System.Text.Json;
using VibeShelf.Core.Data;
using VibeShelf.Core.Extraction;

namespace VibeShelf.Tests;

public class LlmExtractionTests
{
    private static readonly Post Post = new() { Id = "p1", Title = "Orange vibes", Permalink = "https://reddit.com/r/x/p1" };

    private static Comment C(string id, string body, string parent = "t3_p1", string? author = "reader") =>
        new() { Id = id, PostId = "p1", ParentId = parent, Body = body, Author = author };

    [Fact]
    public void Prompt_lists_comments_with_ids_and_parents_and_skips_bots_and_deleted()
    {
        var relevant = LlmExtraction.RelevantComments([
            C("a1", "Tangerine by Christine Mangan"),
            C("a2", "evelyn hugo is so\norange", parent: "t1_a1"),
            C("a3", "Your post will be reviewed", author: "AutoModerator"),
            C("a4", "[deleted]"),
        ]);
        var prompt = LlmExtraction.BuildPrompt(Post, relevant);

        Assert.Contains("Post title: Orange vibes", prompt);
        Assert.Contains("[a1 | post] Tangerine by Christine Mangan", prompt);
        Assert.Contains("[a2 | a1] evelyn hugo is so orange", prompt);
        Assert.DoesNotContain("reviewed", prompt);
        Assert.DoesNotContain("[deleted]", prompt);
    }

    [Fact]
    public void Incremental_prompt_lists_new_comments_with_their_parents_as_context()
    {
        var old1 = C("a1", "The Night Circus!");
        var old2 = C("a2", "Unrelated older comment");
        var reply = C("b1", "> The Night Circus!\nthis, and [Piranesi](https://example.com/piranesi)", parent: "t1_a1");
        var prompt = LlmExtraction.BuildPrompt(Post, [reply], [old1, old2]);

        Assert.Contains("for context only", prompt);
        Assert.Contains("[a1 | post] The Night Circus!", prompt);
        Assert.DoesNotContain("Unrelated older comment", prompt);
        // Quoted parent text and link targets are dropped.
        Assert.Contains("[b1 | a1] this, and Piranesi", prompt);
        Assert.DoesNotContain("example.com", prompt);
        Assert.True(prompt.IndexOf("[a1 |", StringComparison.Ordinal) < prompt.IndexOf("Comments (id", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_keeps_books_from_real_comments_only()
    {
        var relevant = new List<Comment> { C("a1", "x"), C("a2", "y") };
        const string json = """
            {"books": [
              {"comment_id": "a1", "mention": "Tangerine", "title": " Tangerine ", "author": "Christine Mangan"},
              {"comment_id": "a2", "mention": "evelyn hugo", "title": "The Seven Husbands of Evelyn Hugo", "author": null},
              {"comment_id": "zz", "mention": "made up", "title": "Hallucinated", "author": "Nobody"},
              {"comment_id": "a1", "mention": "", "title": "  ", "author": null}
            ]}
            """;

        var books = LlmExtraction.Parse(json, relevant);

        Assert.Equal(2, books.Count);
        Assert.All(books, b => Assert.Equal(MentionKind.Llm, b.Kind));
        Assert.Equal(("a1", "Tangerine", "Christine Mangan"), (books[0].CommentId, books[0].Title, books[0].Author));
        Assert.Null(books[1].Author);
    }

    /// <summary>OpenAI strict mode needs every property required and additionalProperties: false on every object.</summary>
    [Fact]
    public void Schema_is_valid_for_strict_structured_outputs()
    {
        using var doc = JsonDocument.Parse(LlmExtraction.SchemaJson);
        AssertStrict(doc.RootElement);

        static void AssertStrict(JsonElement schema)
        {
            if (schema.TryGetProperty("properties", out var props))
            {
                Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
                var required = schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()).ToHashSet();
                foreach (var p in props.EnumerateObject())
                {
                    Assert.Contains(p.Name, required);
                    AssertStrict(p.Value);
                }
            }
            if (schema.TryGetProperty("items", out var items)) AssertStrict(items);
        }
    }
}
