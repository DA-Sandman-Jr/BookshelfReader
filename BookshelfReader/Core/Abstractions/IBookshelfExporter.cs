using BookshelfReader.Core.Models;

namespace BookshelfReader.Core.Abstractions;

/// <summary>
/// Turns parse results into a spreadsheet with one row per book. Exports hold
/// book data only; uploaded images are never part of them.
/// </summary>
public interface IBookshelfExporter
{
    BookshelfExportFile Export(BookshelfExportRequest request, BookshelfExportFormat format);
}
