using System.Text;
using System.Xml;
using BookshelfReader.Core.Models;

namespace BookshelfReader.Infrastructure.Export;

/// <summary>One spreadsheet cell: sanitized text, a number, or empty.</summary>
internal readonly record struct ExportCell(string? Text, double? Number)
{
    public bool IsEmpty => Number is null && string.IsNullOrEmpty(Text);
}

internal sealed record ExportColumn(string Header, double Width);

/// <summary>
/// Flattens export requests into the format-neutral table both writers share:
/// one row per book, in request order, with every text cell made safe to
/// write as XML and short enough for an Excel cell.
/// </summary>
internal sealed class BookExportTable
{
    // Excel's per-cell limit is 32,767 characters; one is left for the CSV
    // writer's formula-neutralizing prefix.
    internal const int MaxCellLength = 32_766;

    private const string ListSeparator = "; ";

    public static IReadOnlyList<ExportColumn> Columns { get; } =
    [
        new("Photo", 24),
        new("Book #", 8),
        new("Title", 40),
        new("Author", 28),
        new("Catalog match", 14),
        new("Recognition confidence (%)", 14),
        new("Publish year", 12),
        new("ISBN", 16),
        new("Genres", 28),
        new("Subjects", 40),
        new("Recognized title", 36),
        new("Recognized author", 26),
        new("Notes", 48)
    ];

    private BookExportTable(IReadOnlyList<ExportCell[]> rows)
    {
        Rows = rows;
    }

    public IReadOnlyList<ExportCell[]> Rows { get; }

    public static BookExportTable Create(BookshelfExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rows = new List<ExportCell[]>();
        int photoNumber = 0;
        foreach (BookshelfExportImage image in request.Images ?? [])
        {
            photoNumber++;
            if (image?.Books is null)
            {
                continue;
            }

            string label = Clean(image.Label);
            string photo = label.Length > 0 ? label : $"Photo {photoNumber}";
            int bookNumber = 0;
            foreach (BookCandidate book in image.Books)
            {
                if (book is null)
                {
                    continue;
                }

                bookNumber++;
                rows.Add(CreateRow(photo, bookNumber, book));
            }
        }

        return new BookExportTable(rows);
    }

    private static ExportCell[] CreateRow(string photo, int bookNumber, BookCandidate book)
    {
        BookMetadata? metadata = book.Metadata;
        return
        [
            Text(photo),
            new ExportCell(null, bookNumber),
            Text(FirstNonBlank(metadata?.Title, book.Title, book.RawText)),
            Text(FirstNonBlank(metadata?.Author, book.Author)),
            Text(metadata is null ? "No" : "Yes"),
            double.IsFinite(book.Confidence)
                ? new ExportCell(null, Math.Round(Math.Clamp(book.Confidence, 0, 1) * 100))
                : default,
            metadata?.PublishYear is int year ? new ExportCell(null, year) : default,
            Text(metadata?.Isbn),
            Join(book.Genres),
            Join(metadata?.Subjects),
            Text(book.Title),
            Text(book.Author),
            Join(book.Notes)
        ];
    }

    private static string? FirstNonBlank(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    private static ExportCell Text(string? value)
    {
        return new ExportCell(Truncate(Clean(value)), null);
    }

    private static ExportCell Join(IEnumerable<string?>? values)
    {
        if (values is null)
        {
            return default;
        }

        IEnumerable<string> parts = values.Select(Clean).Where(part => part.Length > 0);
        return new ExportCell(Truncate(string.Join(ListSeparator, parts)), null);
    }

    /// <summary>
    /// Replaces control characters (including tabs and line breaks) with spaces,
    /// drops characters XML 1.0 cannot carry, and trims. Values come from a
    /// vision model reading arbitrary photos and from the caller's request.
    /// </summary>
    internal static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char current = value[i];
            if (char.IsControl(current))
            {
                builder.Append(' ');
            }
            else if (XmlConvert.IsXmlChar(current))
            {
                builder.Append(current);
            }
            else if (char.IsHighSurrogate(current) && i + 1 < value.Length
                && XmlConvert.IsXmlSurrogatePair(value[i + 1], current))
            {
                builder.Append(current).Append(value[i + 1]);
                i++;
            }
        }

        return builder.ToString().Trim();
    }

    private static string Truncate(string value)
    {
        if (value.Length <= MaxCellLength)
        {
            return value;
        }

        int length = char.IsHighSurrogate(value[MaxCellLength - 1]) ? MaxCellLength - 1 : MaxCellLength;
        return value[..length];
    }
}
