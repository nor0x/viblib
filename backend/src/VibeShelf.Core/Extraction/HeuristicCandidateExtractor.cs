using System.Net;
using System.Text.RegularExpressions;

namespace VibeShelf.Core.Extraction;

/// <summary>
/// Finds strings in a comment that might be book titles. It deliberately over-generates:
/// every candidate is later checked against Open Library by <see cref="BookResolver"/>,
/// and weaker kinds of evidence need a closer, more popular catalog match to survive.
/// </summary>
public static partial class HeuristicCandidateExtractor
{
    private const int MaxTitleWords = 12;

    public static IReadOnlyList<BookCandidate> Extract(string commentId, string body, bool isTopLevel)
    {
        var results = new List<BookCandidate>();
        if (body.Trim() is "[removed]" or "[deleted]") return results;
        var seen = new HashSet<string>();

        void Add(string title, string? author, MentionKind kind, string mention)
        {
            title = CleanTitle(title);
            author = author is null ? null : CleanAuthor(author);
            if (author is { Length: 0 }) author = null;
            var words = TextNormalizer.WordCount(title);
            if (words is 0 or > MaxTitleWords || title.Length < 2) return;
            if (TextNormalizer.NormalizeTitle(title).Length < 2) return;
            if (kind != MentionKind.TitleByAuthor && IsChatter(title)) return;
            if (seen.Add($"{TextNormalizer.NormalizeTitle(title)}|{kind}"))
                results.Add(new BookCandidate(commentId, title, author, kind, mention.Trim()));
        }

        foreach (var rawLine in Preprocess(body).Split('\n'))
        {
            var line = ListMarker().Replace(rawLine, "").Trim();
            if (line.Length == 0) continue;

            // 1. Emphasis, optionally followed by "by Author".
            foreach (Match m in Emphasis().Matches(line))
            {
                var title = m.Groups["t"].Value;
                var author = AuthorAfter(line, m.Index + m.Length);
                Add(title, author, author is null ? MentionKind.Emphasized : MentionKind.TitleByAuthor, m.Value);
            }

            // 2. Quoted titles.
            foreach (Match m in Quoted().Matches(line))
            {
                var title = m.Groups["t"].Value;
                var author = AuthorAfter(line, m.Index + m.Length);
                Add(title, author, author is null ? MentionKind.Quoted : MentionKind.TitleByAuthor, m.Value);
            }

            var plain = StripEmphasis(line);
            var foundByAuthor = false;

            // 3. "Title by Author" (several per line: "A by B and C by D").
            foreach (Match m in By().Matches(plain))
            {
                var isBy = m.Value.Trim().Equals("by", StringComparison.OrdinalIgnoreCase);
                // Authors are verified against the catalog, so a loose lowercase guess is cheap to try after "by".
                var author = AuthorAt(plain, m.Index + m.Length, allowLowercase: false)
                             ?? (isBy ? AuthorAt(plain, m.Index + m.Length, allowLowercase: true) : null);
                if (author is null || ChatterWords.Contains(author.Split(' ')[0].ToLowerInvariant())) continue;
                foreach (var title in TitleBefore(plain, m.Index))
                {
                    Add(title, author, MentionKind.TitleByAuthor, $"{title} by {author}");
                    foundByAuthor = true;
                }
            }

            // 4. Short lines in direct replies to the post are often bare titles.
            if (isTopLevel && !foundByAuthor)
            {
                foreach (var item in SplitListLine(plain))
                {
                    var t = item.Trim().TrimEnd('.', '!', ',', ';', ':').Trim();
                    if (t.EndsWith('?')) continue;
                    var wc = TextNormalizer.WordCount(t);
                    if (wc is >= 1 and <= 8) Add(t, null, MentionKind.ShortLine, t);
                }
            }

            // 5. Title Case runs inside running text.
            if (!foundByAuthor)
            {
                foreach (var run in TitleCaseRuns(plain)) Add(run, null, MentionKind.TitleCaseRun, run);
            }
        }

        return results;
    }

    internal static string Preprocess(string body)
    {
        var s = WebUtility.HtmlDecode(body).Replace("\r", "");
        s = Spoiler().Replace(s, "$1");
        s = string.Join('\n', s.Split('\n').Where(l => !l.TrimStart().StartsWith('>')));
        s = MarkdownLink().Replace(s, "$1");
        s = Url().Replace(s, " ");
        s = s.Replace('’', '\'').Replace('‘', '\'');
        return s;
    }

    /// <summary>Author name right after an emphasized or quoted title: "by Donna Tartt", "- Donna Tartt", ", Donna Tartt".</summary>
    private static string? AuthorAfter(string line, int index)
    {
        if (index >= line.Length) return null;
        var m = AuthorAfterMarker().Match(line[index..]);
        return m.Success ? m.Groups["a"].Value.Trim() : null;
    }

    /// <summary>Author name starting at <paramref name="index"/> (just after the word "by").</summary>
    private static string? AuthorAt(string line, int index, bool allowLowercase)
    {
        if (index >= line.Length) return null;
        var m = (allowLowercase ? AuthorLeadLoose() : AuthorLead()).Match(line[index..]);
        return m.Success ? m.Groups["a"].Value.Trim() : null;
    }

    /// <summary>
    /// Text before " by " that looks like a title. Yields the Title Case span ending at "by" and,
    /// for all-lowercase comments, the clause with lead-in phrases ("I'd recommend") stripped.
    /// </summary>
    private static IEnumerable<string> TitleBefore(string line, int byIndex)
    {
        var before = line[..byIndex];
        var boundary = before.LastIndexOfAny(['.', '!', '?', ';', '(', ')', '|', '•', '—', '–']);
        var clause = before[(boundary + 1)..];
        // Earlier "X by Y," pairs on the same line: start after the previous author's comma.
        var comma = clause.LastIndexOf(", ", StringComparison.Ordinal);
        var tokens = clause.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) yield break;

        // Walk back over title-ish tokens.
        var start = tokens.Length;
        for (var i = tokens.Length - 1; i >= 0; i--)
        {
            var t = tokens[i].Trim('"', '\'', ',');
            if (t.Length == 0) break;
            if (IsCapitalized(t) || char.IsDigit(t[0])) { start = i; continue; }
            if (TitleJoiners.Contains(t.ToLowerInvariant()) && i > 0) continue;
            break;
        }
        while (start < tokens.Length && TitleJoiners.Contains(tokens[start].ToLowerInvariant()) &&
               tokens[start].ToLowerInvariant() is not ("the" or "a" or "an")) start++;
        if (start < tokens.Length)
        {
            var title = string.Join(' ', tokens[start..]);
            var m = LeadInStrict().Match(title);
            var stripped = (m.Success ? title[m.Length..] : title).Trim();
            if (stripped.Length > 0) yield return stripped;
        }

        // Mixed or lowercase titles ("The bear and the Nightingale") break the Title Case walk,
        // so also offer the whole clause; the catalog check on title + author picks the right one.
        if (start == 0) yield break;
        var whole = StripLeadIn((comma >= 0 ? clause[(comma + 2)..] : clause).Trim());
        if (whole.Length > 0 && TextNormalizer.WordCount(whole) <= 7) yield return whole;
    }

    private static IEnumerable<string> TitleCaseRuns(string line)
    {
        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var i = 0;
        while (i < tokens.Length)
        {
            if (!IsCapitalized(Clean(tokens[i])) || (i == 0 || EndsSentence(tokens[i - 1])) && !IsTitleStart(tokens, i))
            {
                i++;
                continue;
            }
            var j = i;
            var lastCap = i;
            while (j + 1 < tokens.Length && !EndsClause(tokens[j]))
            {
                var next = Clean(tokens[j + 1]);
                if (IsCapitalized(next) || char.IsDigit(next.FirstOrDefault())) { j++; lastCap = j; continue; }
                if (TitleJoiners.Contains(next.ToLowerInvariant())) { j++; continue; }
                break;
            }
            var words = tokens[i..(lastCap + 1)].Select(Clean).ToArray();
            // Single capitalized words are mostly names and sentence starts; need at least two.
            if (words.Length >= 2 && !words.All(w => Pronouns.Contains(w.ToLowerInvariant())))
                yield return string.Join(' ', words);
            i = lastCap + 1;
        }

        static string Clean(string t) => t.Trim('"', '\'', ',', '.', '!', '?', ';', ':', '(', ')', '*', '_');
        static bool EndsSentence(string t) => t.EndsWith('.') || t.EndsWith('!') || t.EndsWith('?');
        static bool EndsClause(string t) => EndsSentence(t) || t.EndsWith(',') || t.EndsWith(';') || t.EndsWith(':');
    }

    /// <summary>
    /// Sentence starts are capitalized anyway, so a run there must be followed by another
    /// capitalized word and must not start with an everyday word ("Braiding Sweetgrass felt…" yes, "My Mom…" no).
    /// </summary>
    private static bool IsTitleStart(string[] tokens, int i)
    {
        if (i + 1 >= tokens.Length) return false;
        var first = tokens[i].Trim('"', ',', '.', '!', '?').ToLowerInvariant();
        var next = tokens[i + 1].Trim('"', ',', '.', '!', '?');
        if (first is "the" or "a") return IsCapitalized(next);
        return IsCapitalized(next) && !ChatterWords.Contains(first) && !SentenceStarters.Contains(first);
    }

    private static readonly HashSet<string> SentenceStarters =
    [
        "if", "not", "well", "but", "anything", "honestly", "omg", "definitely", "maybe", "try", "also", "sorry", "hi",
        "hello", "check", "commenting", "following", "saving", "def", "edit", "update", "personally", "currently",
    ];

    private static IEnumerable<string> SplitListLine(string line)
    {
        // "Rebecca, Jane Eyre, and Wuthering Heights" – but not "messy relationships, nature feels, folklore".
        if (line.Count(c => c == ',') >= 2 || line.Contains(" / ") || line.Contains(" | "))
        {
            var items = ListSeparator().Split(line).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var lowercaseComment = IsLowercase(line);
            if (items.All(x => TextNormalizer.WordCount(x) <= 6 && (lowercaseComment || char.IsUpper(x[0]) || char.IsDigit(x[0]))))
                return items;
        }
        return [line];
    }

    private static string CleanTitle(string s)
    {
        s = s.Trim().Trim('"', '\'', '*', '_', '“', '”', ',', '.', ':', ';', '-', '(', ')').Trim();
        return Regex.Replace(s, @"\s+", " ");
    }

    private static string CleanAuthor(string s)
    {
        // A name ends at a sentence period: "T.J. Klune. It has…" (initials like "T.J." don't count).
        var tokens = Regex.Split(s.Trim(), @"\s+");
        var keep = tokens.Length;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].EndsWith('.') && !Initials().IsMatch(tokens[i])) { keep = i + 1; break; }
        }
        s = string.Join(' ', tokens[..keep]);
        s = s.Trim().TrimEnd('.', ',', ';', ':', '!', '?', ')', '*').Trim();
        // "Donna Tartt and" / "Donna Tartt is": AuthorLead stops on lowercase, so only trailing particles remain.
        return Regex.Replace(s, @"\s+(?:and|or|is|was|but)$", "", RegexOptions.IgnoreCase);
    }

    private static string StripEmphasis(string s) => s.Replace("**", "").Replace("*", "").Replace("__", " ").Replace("_", " ");

    private static string StripLeadIn(string s)
    {
        var m = LeadIn().Match(s);
        return (m.Success ? s[m.Length..] : s).Trim();
    }

    private static bool IsCapitalized(string t) => t.Length > 0 && char.IsUpper(t[0]);

    private static bool IsLowercase(string s) => !s.Any(char.IsUpper);

    /// <summary>Candidates made only of conversational words ("Me too!", "This def fits") are not titles.</summary>
    internal static bool IsChatter(string title)
    {
        var words = TextNormalizer.NormalizeTitle(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 || words.All(w => ChatterWords.Contains(w));
    }

    private static readonly HashSet<string> TitleJoiners =
    [
        "of", "the", "a", "an", "and", "in", "on", "to", "for", "with", "at", "from", "is", "or", "&", "into", "under",
        "over", "upon", "between", "my", "our", "your", "their", "his", "her",
    ];

    private static readonly HashSet<string> Pronouns = ["i", "i'm", "i've", "i'd", "it", "we", "you", "he", "she", "they", "this", "that", "my", "oh", "op"];

    private static readonly HashSet<string> ChatterWords =
    [
        "i", "me", "my", "mine", "you", "your", "yours", "we", "us", "our", "he", "she", "they", "them", "it", "its", "it's",
        "i'm", "i've", "i'd", "you're", "that's", "this", "that", "these", "those", "here", "there", "so", "too", "also",
        "very", "really", "def", "definitely", "totally", "absolutely", "exactly", "same", "yes", "yeah", "yep", "no",
        "nope", "not", "ok", "okay", "lol", "lmao", "omg", "oh", "wow", "thanks", "thank", "thx", "ty", "please", "pls",
        "love", "loved", "like", "liked", "agree", "agreed", "fits", "fit", "this", "one", "came", "say", "said", "to",
        "the", "a", "an", "and", "or", "of", "for", "in", "on", "is", "was", "be", "been", "are", "do", "did", "does",
        "great", "good", "nice", "perfect", "beautiful", "amazing", "awesome", "cool", "vibe", "vibes", "book", "books",
        "read", "reading", "recommend", "recommendation", "suggest", "suggestion", "seconded", "second", "upvote",
        "edit", "what", "who", "why", "how", "when", "where", "which", "all", "any", "some", "more", "much", "many",
        "just", "only", "even", "still", "what's", "can't", "don't", "didn't", "isn't", "wasn't", "haha", "hahaha",
        "post", "picture", "pictures", "pic", "pics", "image", "images", "op", "sub", "subreddit", "with", "at", "by",
        "myself", "something", "anything", "everything", "nothing", "think", "thought", "feel", "feels", "felt",
        "know", "see", "saw", "look", "looks", "looking", "want", "need", "got", "get", "have", "has", "had", "would",
        "could", "should", "will", "can", "maybe", "probably", "same", "here", "too", "again", "first", "best",
    ];

    [GeneratedRegex(@"^\s*(?:[-*+•]|\d{1,2}[.)])\s+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"(?<!\*)\*{1,2}(?<t>[^*\n]{2,90}?)\*{1,2}(?!\*)|(?<![\w_])_{1,2}(?<t>[^_\n]{2,90}?)_{1,2}(?![\w_])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"[""“](?<t>[^""“”\n]{2,90})[""”]")]
    private static partial Regex Quoted();

    /// <summary>"Title by Author" or "Title - Author".</summary>
    [GeneratedRegex(@"\s(?:[bB]y|-|–|—)\s")]
    private static partial Regex By();

    [GeneratedRegex(@"^\s*(?<a>(?:[A-Z][\p{L}'.\-]*)(?:\s+(?:(?:de|du|van|von|der|le|la|del|di|da)\s+)?[A-Z][\p{L}'.\-]*){0,3})")]
    private static partial Regex AuthorLead();

    [GeneratedRegex(@"^\s*(?:[bB]y|,|-|–|—)\s*(?:by\s+)?(?<a>(?:[A-Z][\p{L}'.\-]*)(?:\s+(?:(?:de|du|van|von|der|le|la|del|di|da)\s+)?[A-Z][\p{L}'.\-]*){0,3})")]
    private static partial Regex AuthorAfterMarker();

    [GeneratedRegex(@"^\s*(?<a>[\p{L}'.\-]+(?:\s+[\p{L}'.\-]+)?)")]
    private static partial Regex AuthorLeadLoose();

    /// <summary>Lead-in words before a capitalized title: "Also The Secret History", "I'd recommend Rebecca".</summary>
    [GeneratedRegex(@"^(?:(?:i|i'd|i'll|i'm|i've|also|maybe|perhaps|definitely|def|probably|try|read|reread|recommend|suggest|plus|and|or|but|honestly|yes|yeah|oh|omg|ooh|hmm|seconding|highly|totally|really|loved|liked|enjoyed|check out|how about|what about)\s+)+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadInStrict();

    /// <summary>Looser lead-ins for all-lowercase comments: "i think you'd like …", "this reminds me of …".</summary>
    [GeneratedRegex(@"^(?:(?:i|i'd|i'll|i'm|i've|you|you'd|you'll|should|would|could|might|highly|strongly|totally|really|also|maybe|perhaps|definitely|def|probably|try|trying|read|reading|reread|recommend|recommending|suggest|suggesting|check out|loved?|liked?|enjoyed|reminds? me of|reminded me of|think(?:ing)? of|thought of|think|go with|how about|what about|plus|and|or|but|honestly|immediately|instantly|this|it|gives? me|giving me|vibes? of|feels? like|felt like|has|have|got|there's|is|was|so|yes|yeah|oh|omg|ooh|hmm|seconding|came here to (?:say|suggest|recommend))\s+)+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadIn();

    [GeneratedRegex(@"^(?:\p{Lu}\.)+$")]
    private static partial Regex Initials();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex Url();

    [GeneratedRegex(@">!(.*?)!<")]
    private static partial Regex Spoiler();

    [GeneratedRegex(@"\s*(?:,\s*(?:and\s+|or\s+)?|\s/\s|\s\|\s)\s*")]
    private static partial Regex ListSeparator();
}
