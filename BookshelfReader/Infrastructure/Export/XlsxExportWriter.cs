using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace BookshelfReader.Infrastructure.Export;

/// <summary>
/// Writes a minimal Office Open XML workbook with a single "Books" sheet: a
/// bold, frozen, filterable header row above one row per book. Text is stored
/// as inline strings, which spreadsheet apps never evaluate as formulas.
/// </summary>
internal static class XlsxExportWriter
{
    private const string SheetName = "Books";
    private const string MainNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string DocumentRelationshipsNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string RelationshipTypeBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string HeaderStyleIndex = "1";

    private static readonly XmlWriterSettings WriterSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        CloseOutput = false
    };

    public static byte[] Write(BookExportTable table)
    {
        IReadOnlyList<ExportColumn> columns = BookExportTable.Columns;
        string range = $"A1:{ColumnName(columns.Count - 1)}{table.Rows.Count + 1}";

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WritePart(archive, "[Content_Types].xml", WriteContentTypes);
            WritePart(archive, "_rels/.rels", writer => WriteRelationships(writer,
                ("rId1", "officeDocument", "xl/workbook.xml")));
            WritePart(archive, "xl/workbook.xml", writer => WriteWorkbook(writer, range));
            WritePart(archive, "xl/_rels/workbook.xml.rels", writer => WriteRelationships(writer,
                ("rId1", "worksheet", "worksheets/sheet1.xml"),
                ("rId2", "styles", "styles.xml")));
            WritePart(archive, "xl/styles.xml", WriteStyles);
            WritePart(archive, "xl/worksheets/sheet1.xml", writer => WriteSheet(writer, table, range));
        }

        return output.ToArray();
    }

    private static void WritePart(ZipArchive archive, string path, Action<XmlWriter> write)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using var writer = XmlWriter.Create(stream, WriterSettings);
        writer.WriteStartDocument(standalone: true);
        write(writer);
        writer.WriteEndDocument();
    }

    private static void WriteContentTypes(XmlWriter writer)
    {
        const string ns = "http://schemas.openxmlformats.org/package/2006/content-types";
        const string officeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        writer.WriteStartElement("Types", ns);
        WriteElement(writer, "Default", ns, ("Extension", "rels"),
            ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
        WriteElement(writer, "Default", ns, ("Extension", "xml"), ("ContentType", "application/xml"));
        WriteElement(writer, "Override", ns, ("PartName", "/xl/workbook.xml"),
            ("ContentType", officeType + "sheet.main+xml"));
        WriteElement(writer, "Override", ns, ("PartName", "/xl/worksheets/sheet1.xml"),
            ("ContentType", officeType + "worksheet+xml"));
        WriteElement(writer, "Override", ns, ("PartName", "/xl/styles.xml"),
            ("ContentType", officeType + "styles+xml"));
        writer.WriteEndElement();
    }

    private static void WriteRelationships(XmlWriter writer, params (string Id, string Type, string Target)[] relationships)
    {
        writer.WriteStartElement("Relationships", RelationshipsNamespace);
        foreach ((string id, string type, string target) in relationships)
        {
            WriteElement(writer, "Relationship", RelationshipsNamespace,
                ("Id", id), ("Type", RelationshipTypeBase + type), ("Target", target));
        }

        writer.WriteEndElement();
    }

    private static void WriteWorkbook(XmlWriter writer, string range)
    {
        writer.WriteStartElement("workbook", MainNamespace);
        writer.WriteAttributeString("xmlns", "r", null, DocumentRelationshipsNamespace);
        writer.WriteStartElement("sheets", MainNamespace);
        writer.WriteStartElement("sheet", MainNamespace);
        writer.WriteAttributeString("name", SheetName);
        writer.WriteAttributeString("sheetId", "1");
        writer.WriteAttributeString("id", DocumentRelationshipsNamespace, "rId1");
        writer.WriteEndElement();
        writer.WriteEndElement();

        // Excel records the header filter's range under this reserved name.
        writer.WriteStartElement("definedNames", MainNamespace);
        writer.WriteStartElement("definedName", MainNamespace);
        writer.WriteAttributeString("name", "_xlnm._FilterDatabase");
        writer.WriteAttributeString("localSheetId", "0");
        writer.WriteAttributeString("hidden", "1");
        writer.WriteString($"{SheetName}!{AbsoluteRange(range)}");
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter writer)
    {
        writer.WriteStartElement("styleSheet", MainNamespace);

        writer.WriteStartElement("fonts", MainNamespace);
        writer.WriteAttributeString("count", "2");
        WriteFont(writer, bold: false);
        WriteFont(writer, bold: true);
        writer.WriteEndElement();

        writer.WriteStartElement("fills", MainNamespace);
        writer.WriteAttributeString("count", "2");
        foreach (string pattern in new[] { "none", "gray125" })
        {
            writer.WriteStartElement("fill", MainNamespace);
            WriteElement(writer, "patternFill", MainNamespace, ("patternType", pattern));
            writer.WriteEndElement();
        }

        writer.WriteEndElement();

        writer.WriteStartElement("borders", MainNamespace);
        writer.WriteAttributeString("count", "1");
        writer.WriteStartElement("border", MainNamespace);
        foreach (string side in new[] { "left", "right", "top", "bottom", "diagonal" })
        {
            WriteElement(writer, side, MainNamespace);
        }

        writer.WriteEndElement();
        writer.WriteEndElement();

        writer.WriteStartElement("cellStyleXfs", MainNamespace);
        writer.WriteAttributeString("count", "1");
        WriteElement(writer, "xf", MainNamespace, ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"));
        writer.WriteEndElement();

        writer.WriteStartElement("cellXfs", MainNamespace);
        writer.WriteAttributeString("count", "2");
        WriteElement(writer, "xf", MainNamespace, ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"),
            ("borderId", "0"), ("xfId", "0"));
        WriteElement(writer, "xf", MainNamespace, ("numFmtId", "0"), ("fontId", "1"), ("fillId", "0"),
            ("borderId", "0"), ("xfId", "0"), ("applyFont", "1"));
        writer.WriteEndElement();

        writer.WriteStartElement("cellStyles", MainNamespace);
        writer.WriteAttributeString("count", "1");
        WriteElement(writer, "cellStyle", MainNamespace, ("name", "Normal"), ("xfId", "0"), ("builtinId", "0"));
        writer.WriteEndElement();

        writer.WriteEndElement();
    }

    private static void WriteFont(XmlWriter writer, bool bold)
    {
        writer.WriteStartElement("font", MainNamespace);
        if (bold)
        {
            WriteElement(writer, "b", MainNamespace);
        }

        WriteElement(writer, "sz", MainNamespace, ("val", "11"));
        WriteElement(writer, "name", MainNamespace, ("val", "Calibri"));
        writer.WriteEndElement();
    }

    private static void WriteSheet(XmlWriter writer, BookExportTable table, string range)
    {
        IReadOnlyList<ExportColumn> columns = BookExportTable.Columns;
        writer.WriteStartElement("worksheet", MainNamespace);
        WriteElement(writer, "dimension", MainNamespace, ("ref", range));

        writer.WriteStartElement("sheetViews", MainNamespace);
        writer.WriteStartElement("sheetView", MainNamespace);
        writer.WriteAttributeString("workbookViewId", "0");
        WriteElement(writer, "pane", MainNamespace, ("ySplit", "1"), ("topLeftCell", "A2"),
            ("activePane", "bottomLeft"), ("state", "frozen"));
        writer.WriteEndElement();
        writer.WriteEndElement();

        writer.WriteStartElement("cols", MainNamespace);
        for (int i = 0; i < columns.Count; i++)
        {
            string index = (i + 1).ToString(CultureInfo.InvariantCulture);
            WriteElement(writer, "col", MainNamespace, ("min", index), ("max", index),
                ("width", columns[i].Width.ToString(CultureInfo.InvariantCulture)), ("customWidth", "1"));
        }

        writer.WriteEndElement();

        writer.WriteStartElement("sheetData", MainNamespace);
        WriteRow(writer, 1, columns.Select(column => new ExportCell(column.Header, null)).ToArray(), HeaderStyleIndex);
        for (int i = 0; i < table.Rows.Count; i++)
        {
            WriteRow(writer, i + 2, table.Rows[i], styleIndex: null);
        }

        writer.WriteEndElement();

        WriteElement(writer, "autoFilter", MainNamespace, ("ref", range));
        writer.WriteEndElement();
    }

    private static void WriteRow(XmlWriter writer, int rowNumber, ExportCell[] cells, string? styleIndex)
    {
        string row = rowNumber.ToString(CultureInfo.InvariantCulture);
        writer.WriteStartElement("row", MainNamespace);
        writer.WriteAttributeString("r", row);
        for (int i = 0; i < cells.Length; i++)
        {
            ExportCell cell = cells[i];
            if (cell.IsEmpty)
            {
                continue;
            }

            writer.WriteStartElement("c", MainNamespace);
            writer.WriteAttributeString("r", ColumnName(i) + row);
            if (styleIndex is not null)
            {
                writer.WriteAttributeString("s", styleIndex);
            }

            if (cell.Number is double number)
            {
                writer.WriteElementString("v", MainNamespace, number.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteAttributeString("t", "inlineStr");
                writer.WriteStartElement("is", MainNamespace);
                writer.WriteElementString("t", MainNamespace, cell.Text);
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteElement(XmlWriter writer, string name, string ns, params (string Name, string Value)[] attributes)
    {
        writer.WriteStartElement(name, ns);
        foreach ((string attributeName, string value) in attributes)
        {
            writer.WriteAttributeString(attributeName, value);
        }

        writer.WriteEndElement();
    }

    /// <summary>Converts a zero-based column index to its letters: 0 is A, 25 is Z, 26 is AA.</summary>
    internal static string ColumnName(int index)
    {
        string name = string.Empty;
        for (int value = index + 1; value > 0; value = (value - 1) / 26)
        {
            name = (char)('A' + ((value - 1) % 26)) + name;
        }

        return name;
    }

    private static string AbsoluteRange(string range)
    {
        string[] corners = range.Split(':');
        return string.Join(':', corners.Select(corner =>
        {
            int digitStart = corner.AsSpan().IndexOfAnyInRange('0', '9');
            return $"${corner[..digitStart]}${corner[digitStart..]}";
        }));
    }
}
