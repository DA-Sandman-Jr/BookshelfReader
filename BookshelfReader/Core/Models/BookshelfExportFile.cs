namespace BookshelfReader.Core.Models;

/// <summary>Spreadsheet formats a bookshelf export can be written in.</summary>
public enum BookshelfExportFormat
{
    /// <summary>UTF-8 comma-separated values with a byte-order mark, for any spreadsheet or script.</summary>
    Csv,

    /// <summary>An Excel workbook (Office Open XML) with a frozen, filterable header row.</summary>
    Xlsx
}

/// <summary>A generated export file, ready to return as a download.</summary>
public sealed record BookshelfExportFile(byte[] Content, string ContentType, string FileExtension)
{
    public const string CsvContentType = "text/csv; charset=utf-8";

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
