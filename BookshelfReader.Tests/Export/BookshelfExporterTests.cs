using System.Text;
using BookshelfReader.Core.Models;
using BookshelfReader.Infrastructure.Export;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Xunit;

namespace BookshelfReader.Tests.Export;

public class BookshelfExporterTests
{
    private const int TitleColumn = 2;
    private readonly BookshelfExporter _exporter = new();

    [Fact]
    public void Csv_WritesBomHeaderAndOneRowPerBookAcrossPhotosInOrder()
    {
        BookshelfExportRequest request = CreateRequest(
            ("kitchen.jpg", new[] { Book("Dune", "Frank Herbert"), Book("Emma", "Jane Austen") }),
            ("hall.png", new[] { Book("Beloved", "Toni Morrison") }));

        BookshelfExportFile file = _exporter.Export(request, BookshelfExportFormat.Csv);

        Assert.Equal(BookshelfExportFile.CsvContentType, file.ContentType);
        Assert.Equal("csv", file.FileExtension);
        Assert.Equal(Encoding.UTF8.GetPreamble(), file.Content.Take(3));
        string text = Encoding.UTF8.GetString(file.Content.AsSpan(3));
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);

        List<string[]> rows = CsvTestReader.Parse(text);
        Assert.Equal(BookExportTable.Columns.Select(column => column.Header), rows[0], StringComparer.Ordinal);
        Assert.Equal(4, rows.Count);
        Assert.Equal(new[] { "kitchen.jpg", "1", "Dune" }, rows[1].Take(3), StringComparer.Ordinal);
        Assert.Equal(new[] { "kitchen.jpg", "2", "Emma" }, rows[2].Take(3), StringComparer.Ordinal);
        Assert.Equal(new[] { "hall.png", "1", "Beloved" }, rows[3].Take(3), StringComparer.Ordinal);
    }

    [Fact]
    public void Csv_PrefersCatalogValuesAndKeepsRecognizedValues()
    {
        BookCandidate book = Book("dune messiah", "f herbert", confidence: 0.824);
        book.Genres.AddRange(new[] { "Science Fiction", "Classics" });
        book.Notes.Add("Read by vision model test-model");
        book.Metadata = new BookMetadata
        {
            Title = "Dune Messiah",
            Author = "Frank Herbert",
            PublishYear = 1969,
            Isbn = "0441172695",
            CoverUrl = "https://covers.example/cover.jpg",
            Subjects = new List<string> { "Arrakis", "Fiction" }
        };

        string[] row = ExportCsvRows(CreateRequest(("shelf.jpg", new[] { book })))[1];

        Assert.Equal(
            new[]
            {
                "shelf.jpg", "1", "Dune Messiah", "Frank Herbert", "Yes", "82", "1969", "0441172695",
                "Science Fiction; Classics", "Arrakis; Fiction", "dune messiah", "f herbert",
                "Read by vision model test-model"
            },
            row,
            StringComparer.Ordinal);
        Assert.DoesNotContain(row, cell => cell.Contains("covers.example", StringComparison.Ordinal));
    }

    [Fact]
    public void Csv_WithoutCatalogMatch_UsesRecognizedValuesAndLeavesCatalogCellsEmpty()
    {
        string[] row = ExportCsvRows(CreateRequest(("shelf.jpg", new[] { Book("Unknown Tome", "") })))[1];

        Assert.Equal("Unknown Tome", row[TitleColumn]);
        Assert.Equal("", row[3]);
        Assert.Equal("No", row[4]);
        Assert.Equal("", row[6]);
        Assert.Equal("", row[7]);
    }

    [Fact]
    public void Csv_QuotesFieldsContainingSeparatorsQuotesAndLineBreaks()
    {
        BookshelfExportFile file = _exporter.Export(
            CreateRequest(("a, b.jpg", new[] { Book("The \"Best\" Book, Vol. 1", "Anon") })),
            BookshelfExportFormat.Csv);
        string text = Encoding.UTF8.GetString(file.Content.AsSpan(3));

        Assert.Contains("\"a, b.jpg\",1,\"The \"\"Best\"\" Book, Vol. 1\",Anon,", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"https://evil.example\")")]
    [InlineData("+1+1")]
    [InlineData("-2+3")]
    [InlineData("@SUM(A1)")]
    public void Csv_PrefixesFormulaLikeTextSoSpreadsheetsKeepItAsText(string title)
    {
        string[] row = ExportCsvRows(CreateRequest(("shelf.jpg", new[] { Book(title, "") })))[1];

        Assert.Equal("'" + title, row[TitleColumn]);
    }

    [Fact]
    public void Export_UsesPhotoNumberWhenLabelIsBlank()
    {
        List<string[]> rows = ExportCsvRows(CreateRequest(
            ("first.jpg", new[] { Book("A", "") }),
            ("  ", new[] { Book("B", "") }),
            (null, new[] { Book("C", "") })));

        Assert.Equal(new[] { "first.jpg", "Photo 2", "Photo 3" }, rows.Skip(1).Select(row => row[0]), StringComparer.Ordinal);
    }

    [Fact]
    public void Export_ReplacesControlCharactersAndDropsInvalidXmlCharacters()
    {
        string[] row = ExportCsvRows(CreateRequest(("shelf.jpg", new[] { Book("Line\nBreak\tTab\u0001\uFFFE 📚", "") })))[1];

        Assert.Equal("Line Break Tab  📚", row[TitleColumn]);
    }

    [Fact]
    public void Export_TruncatesTextToTheExcelCellLimitWithoutSplittingSurrogatePairs()
    {
        string title = new string('a', BookExportTable.MaxCellLength - 1) + "📚" + "tail";

        string[] row = ExportCsvRows(CreateRequest(("shelf.jpg", new[] { Book(title, "") })))[1];

        Assert.Equal(BookExportTable.MaxCellLength - 1, row[TitleColumn].Length);
    }

    [Fact]
    public void Xlsx_ProducesSchemaValidWorkbookWithFrozenFilterableHeader()
    {
        BookCandidate tricky = Book("=CMD()|' <x> & \"q\" 📚\u0002", "O'Brien", confidence: 0.5);
        tricky.Metadata = new BookMetadata { Title = "Real Title", PublishYear = 2001, Isbn = "0123456789" };
        BookshelfExportRequest request = CreateRequest(
            ("one.jpg", new[] { Book("Dune", "Frank Herbert"), tricky }),
            ("two.jpg", new[] { Book("Emma", "Jane Austen") }));

        BookshelfExportFile file = _exporter.Export(request, BookshelfExportFormat.Xlsx);

        Assert.Equal(BookshelfExportFile.XlsxContentType, file.ContentType);
        Assert.Equal("xlsx", file.FileExtension);
        using var stream = new MemoryStream(file.Content);
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        Assert.Empty(new OpenXmlValidator().Validate(document));

        WorkbookPart workbookPart = document.WorkbookPart!;
        Sheet sheet = Assert.Single(workbookPart.Workbook!.Sheets!.Elements<Sheet>());
        Assert.Equal("Books", sheet.Name!.Value);
        Worksheet worksheet = workbookPart.WorksheetParts.Single().Worksheet!;
        Assert.Equal("A1:M4", worksheet.GetFirstChild<AutoFilter>()!.Reference!.Value);
        Pane pane = worksheet.Descendants<Pane>().Single();
        Assert.Equal(PaneStateValues.Frozen, pane.State!.Value);
        Assert.Equal(1d, pane.VerticalSplit!.Value);

        var rows = worksheet.Descendants<Row>().ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal(BookExportTable.Columns.Select(column => column.Header), rows[0].Elements<Cell>().Select(CellText), StringComparer.Ordinal);
        Assert.Equal("Real Title", CellText(CellAt(rows[2], "C3")));
        Cell recognizedTitle = CellAt(rows[2], "K3");
        Assert.Equal("=CMD()|' <x> & \"q\" 📚", CellText(recognizedTitle));
        Assert.Equal(CellValues.InlineString, recognizedTitle.DataType!.Value);
        Assert.Null(recognizedTitle.CellFormula);
        Cell publishYear = CellAt(rows[2], "G3");
        Assert.Equal("2001", publishYear.CellValue!.Text);
        Assert.Null(publishYear.DataType);
        Assert.DoesNotContain(rows[2].Elements<Cell>(), cell => cell.CellReference!.Value == "I3");
    }

    [Fact]
    public void Xlsx_WithNoBooks_WritesHeaderRowOnly()
    {
        BookshelfExportFile file = _exporter.Export(CreateRequest(("empty.jpg", Array.Empty<BookCandidate>())), BookshelfExportFormat.Xlsx);

        using var stream = new MemoryStream(file.Content);
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
        Assert.Single(document.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>());
    }

    [Fact]
    public void Export_SkipsNullEntriesFromDirectCallers()
    {
        var request = new BookshelfExportRequest
        {
            Images = new List<BookshelfExportImage>
            {
                null!,
                new() { Label = "shelf.jpg", Books = new List<BookCandidate> { null!, Book("Dune", "") } }
            }
        };

        List<string[]> rows = ExportCsvRows(request);

        string[] row = Assert.Single(rows.Skip(1));
        Assert.Equal(new[] { "shelf.jpg", "1", "Dune" }, row.Take(3), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(12, "M")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void ColumnName_ConvertsZeroBasedIndexToSpreadsheetLetters(int index, string expected)
    {
        Assert.Equal(expected, XlsxExportWriter.ColumnName(index));
    }

    private List<string[]> ExportCsvRows(BookshelfExportRequest request)
    {
        BookshelfExportFile file = _exporter.Export(request, BookshelfExportFormat.Csv);
        return CsvTestReader.Parse(Encoding.UTF8.GetString(file.Content.AsSpan(3)));
    }

    private static Cell CellAt(Row row, string reference)
    {
        return row.Elements<Cell>().Single(cell => cell.CellReference!.Value == reference);
    }

    private static string CellText(Cell cell)
    {
        return cell.InlineString?.Text?.Text ?? cell.CellValue?.Text ?? string.Empty;
    }

    private static BookCandidate Book(string title, string author, double confidence = 0.9)
    {
        return new BookCandidate { Title = title, Author = author, Confidence = confidence, RawText = title };
    }

    private static BookshelfExportRequest CreateRequest(params (string? Label, BookCandidate[] Books)[] images)
    {
        return new BookshelfExportRequest
        {
            Images = images
                .Select(image => new BookshelfExportImage { Label = image.Label, Books = image.Books.ToList() })
                .ToList()
        };
    }
}
