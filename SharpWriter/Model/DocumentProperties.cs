using System;

namespace SharpWriter.Model;

/// <summary>
/// What a document says about itself (File ▸ Properties): title, subject,
/// author, keywords and a description, and when it was made and last saved,
/// and by whom. Kept in .swdoc, and written where each format keeps them:
/// DOCX's core properties, RTF's \info, PDF's metadata, LaTeX's hyperref.
/// </summary>
public sealed record DocumentProperties
{
    public string Title { get; init; } = "";
    public string Subject { get; init; } = "";
    public string Author { get; init; } = "";
    public string Keywords { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>When it was first saved; null before then.</summary>
    public DateTime? Created { get; init; }

    /// <summary>When it was last saved; null before then.</summary>
    public DateTime? Modified { get; init; }

    /// <summary>Who saved it last.</summary>
    public string LastModifiedBy { get; init; } = "";

    public static readonly DocumentProperties Empty = new();

    public bool IsEmpty => Equals(Empty);

    /// <summary>
    /// The properties as a save leaves them: made now if never before, saved
    /// now by this author, and the author filled in when there is none, as Word does.
    /// </summary>
    public DocumentProperties Saved(string author, DateTime now)
    {
        var minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, now.Kind);
        return this with
        {
            Author = Author.Length > 0 ? Author : author,
            Created = Created ?? minute,
            Modified = minute,
            LastModifiedBy = author,
        };
    }
}
