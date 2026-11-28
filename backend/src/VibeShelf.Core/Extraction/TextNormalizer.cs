using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VibeShelf.Core.Extraction;

public static partial class TextNormalizer
{
    /// <summary>Lowercase, strip accents and punctuation, collapse whitespace, drop a leading article.</summary>
    public static string NormalizeTitle(string title) => LeadingArticle().Replace(NormalizeKeepingArticle(title), "");

    /// <summary>
    /// Like <see cref="NormalizeTitle"/> but keeps "the"/"a"/"an": "The Secret History" (Tartt) and
    /// "A Secret History" (Gentle) are different books and must not share a catalog lookup.
    /// </summary>
    public static string NormalizeKeepingArticle(string title)
    {
        var s = StripAccents(title).ToLowerInvariant();
        s = s.Replace('&', ' ').Replace("’", "'");
        s = NonWord().Replace(s, " ");
        return Spaces().Replace(s, " ").Trim();
    }

    /// <summary>"the", "a", "an" or "" for the start of a title.</summary>
    public static string LeadingArticleOf(string title) =>
        LeadingArticle().Match(NormalizeKeepingArticle(title)) is { Success: true } m ? m.Value.Trim() : "";

    /// <summary>
    /// Identity of a book for de-duplication: main title (no subtitle or "(series) 1-8") plus author
    /// surname. Open Library has duplicate works for many books ("Blood Over Bright Haven" by
    /// "M.L. Wang" and "M. L. Wang"); this folds them into one.
    /// </summary>
    public static string TitleKey(string title, string? author) =>
        $"{NormalizeTitle(MainTitle(title))}|{AuthorSurname(author)}";

    /// <summary>Title without a subtitle ("Dune: Deluxe Edition" → "Dune").</summary>
    public static string MainTitle(string title)
    {
        var cut = title.IndexOfAny([':', '(', '[']);
        return cut > 0 ? title[..cut].Trim() : title.Trim();
    }

    public static string NormalizeAuthor(string? author) =>
        author is null ? "" : Spaces().Replace(NonWord().Replace(StripAccents(author).ToLowerInvariant(), " "), " ").Trim();

    public static string BookKey(string title, string? author) =>
        $"t:{NormalizeTitle(title)}|{AuthorSurname(author)}";

    public static string AuthorSurname(string? author)
    {
        var parts = NormalizeAuthor(author).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "" : parts[^1];
    }

    /// <summary>Similarity in [0,1] based on Levenshtein distance of normalized strings.</summary>
    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        var d = Levenshtein(a, b);
        return 1.0 - (double)d / Math.Max(a.Length, b.Length);
    }

    /// <summary>Best similarity of a candidate title against a catalog title or its main title.</summary>
    public static double TitleSimilarity(string candidate, string catalogTitle)
    {
        var c = NormalizeTitle(candidate);
        var full = NormalizeTitle(catalogTitle);
        var main = NormalizeTitle(MainTitle(catalogTitle));
        return Math.Max(Similarity(c, full), Similarity(c, main));
    }

    /// <summary>True when the author surnames line up (handles "Tartt" vs "Donna Tartt").</summary>
    public static bool AuthorMatches(string? candidate, IEnumerable<string> catalogAuthors)
    {
        var c = NormalizeAuthor(candidate);
        if (c.Length == 0) return false;
        var cTokens = c.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var author in catalogAuthors)
        {
            var a = NormalizeAuthor(author);
            if (a.Length == 0) continue;
            if (Similarity(c, a) >= 0.8) return true;
            var aTokens = a.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (aTokens.Length > 0 && cTokens.Any(t => t.Length > 2 && Similarity(t, aTokens[^1]) >= 0.85)) return true;
        }
        return false;
    }

    /// <summary>
    /// Open Library stores many titles in sentence case ("Behind her eyes"). Title-case those;
    /// leave titles that already capitalize their content words alone.
    /// </summary>
    public static string DisplayTitle(string title)
    {
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // "The CIDER HOUSE RULES" → lowercase shouted words first; short ones may be acronyms.
        for (var i = 0; i < words.Length; i++)
            if (words[i].Length >= 4 && words[i].All(ch => !char.IsLetter(ch) || char.IsUpper(ch)) && words[i].Any(char.IsLetter))
                words[i] = words[i].ToLowerInvariant();
        var needsCasing = words.Skip(1).Any(w => char.IsLower(w[0]) && !MinorWords.Contains(w.ToLowerInvariant()))
                          || words.Length > 0 && char.IsLower(words[0][0]);
        if (!needsCasing) return string.Join(' ', words);
        var afterColon = true;
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (afterColon || !MinorWords.Contains(w.ToLowerInvariant()))
                words[i] = char.ToUpperInvariant(w[0]) + w[1..];
            afterColon = w.EndsWith(':');
        }
        return string.Join(' ', words);
    }

    private static readonly HashSet<string> MinorWords =
        ["a", "an", "the", "and", "but", "or", "nor", "for", "of", "in", "on", "at", "to", "by", "with", "from", "as", "into", "vs"];

    public static int WordCount(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static string StripAccents(string s)
    {
        var formD = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")]
    private static partial Regex NonWord();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(the|a|an) ")]
    private static partial Regex LeadingArticle();
}
