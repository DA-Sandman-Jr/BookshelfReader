using BookshelfReader.Core.Abstractions;
using BookshelfReader.Core.Models;

namespace BookshelfReader.Infrastructure.Export;

public sealed class BookshelfExporter : IBookshelfExporter
{
    public BookshelfExportFile Export(BookshelfExportRequest request, BookshelfExportFormat format)
    {
        ArgumentNullException.ThrowIfNull(request);

        var table = BookExportTable.Create(request);
        return format switch
        {
            BookshelfExportFormat.Csv => new BookshelfExportFile(
                CsvExportWriter.Write(table), BookshelfExportFile.CsvContentType, "csv"),
            BookshelfExportFormat.Xlsx => new BookshelfExportFile(
                XlsxExportWriter.Write(table), BookshelfExportFile.XlsxContentType, "xlsx"),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported export format.")
        };
    }
}
