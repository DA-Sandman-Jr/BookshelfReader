namespace BookshelfReader.Core.Models;

/// <summary>
/// Parse results to turn into a downloadable spreadsheet, one entry per
/// processed photo in the order its rows should appear. A single-photo export
/// sends one entry; a cumulative session export sends every photo the caller
/// kept for the session. Exports carry book data only, never the uploaded image.
/// </summary>
public sealed class BookshelfExportRequest
{
    public List<BookshelfExportImage> Images { get; set; } = new();
}

/// <summary>
/// One processed photo's books. The shape matches <see cref="ParseResult"/>, so a
/// caller can send a parse result back unchanged, optionally adding a
/// <see cref="Label"/>; fields the export does not use are ignored.
/// </summary>
public sealed class BookshelfExportImage
{
    /// <summary>
    /// Optional display name for the photo, such as its file name. Rows fall
    /// back to "Photo N" (its 1-based position in the request) when it is blank.
    /// </summary>
    public string? Label { get; set; }

    public List<BookCandidate> Books { get; set; } = new();
}
