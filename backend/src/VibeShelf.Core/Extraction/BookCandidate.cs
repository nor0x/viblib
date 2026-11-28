namespace VibeShelf.Core.Extraction;

/// <summary>How a possible book mention was spotted. Determines how much catalog evidence it needs.</summary>
public enum MentionKind
{
    /// <summary>"The Secret History by Donna Tartt"</summary>
    TitleByAuthor,
    /// <summary>*The Secret History* or **The Secret History**</summary>
    Emphasized,
    /// <summary>"The Secret History"</summary>
    Quoted,
    /// <summary>A short line or list item in a top-level reply, e.g. "Firestarter."</summary>
    ShortLine,
    /// <summary>A Title Case run inside a sentence: "makes me think of Fear and Loathing in Las Vegas".</summary>
    TitleCaseRun,
    /// <summary>Extracted by a language model.</summary>
    Llm,
}

public record BookCandidate(string CommentId, string Title, string? Author, MentionKind Kind, string MentionText);
