namespace BookshelfReader.Core.Options;

public sealed class ExportOptions
{
    public const string SectionName = "Export";

    /// <summary>
    /// Maps <c>POST /api/bookshelf/export</c>. The endpoint only formats results
    /// the caller already holds and makes no outbound calls.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Largest accepted JSON request body, in bytes.</summary>
    public int MaxRequestBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>Most photos (parse results) one export can combine.</summary>
    public int MaxImages { get; set; } = 100;

    /// <summary>Most books (rows) one export can contain, across all photos.</summary>
    public int MaxBooks { get; set; } = 5000;
}
