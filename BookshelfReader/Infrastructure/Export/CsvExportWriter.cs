using System.Globalization;
using System.Text;

namespace BookshelfReader.Infrastructure.Export;

/// <summary>
/// Writes RFC 4180 CSV: UTF-8 with a byte-order mark (so Excel detects the
/// encoding), CRLF line endings, and quoting only where a field needs it.
/// </summary>
internal static class CsvExportWriter
{
    private const string LineEnding = "\r\n";

    public static byte[] Write(BookExportTable table)
    {
        var builder = new StringBuilder();
        AppendRow(builder, BookExportTable.Columns.Select(column => new ExportCell(column.Header, null)));
        foreach (ExportCell[] row in table.Rows)
        {
            AppendRow(builder, row);
        }

        string body = builder.ToString();
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] content = new byte[preamble.Length + Encoding.UTF8.GetByteCount(body)];
        preamble.CopyTo(content, 0);
        Encoding.UTF8.GetBytes(body, content.AsSpan(preamble.Length));
        return content;
    }

    private static void AppendRow(StringBuilder builder, IEnumerable<ExportCell> cells)
    {
        bool first = true;
        foreach (ExportCell cell in cells)
        {
            if (!first)
            {
                builder.Append(',');
            }

            builder.Append(FormatField(cell));
            first = false;
        }

        builder.Append(LineEnding);
    }

    internal static string FormatField(ExportCell cell)
    {
        if (cell.Number is double number)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        string text = NeutralizeFormula(cell.Text ?? string.Empty);
        bool needsQuotes = text.AsSpan().IndexOfAny(",\"\r\n") >= 0;
        return needsQuotes ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    /// <summary>
    /// Spreadsheet apps evaluate a CSV field that starts with a formula
    /// character, and book titles come from a vision model reading arbitrary
    /// photos. Prefixing an apostrophe keeps such a field as plain text (OWASP
    /// CSV injection guidance).
    /// </summary>
    private static string NeutralizeFormula(string text)
    {
        return text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? "'" + text
            : text;
    }
}
