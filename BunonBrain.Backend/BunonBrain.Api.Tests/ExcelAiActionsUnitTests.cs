using System.Text.Json.Nodes;
using BunonBrain.Infrastructure.ExcelAi.Actions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Excel AI phase E7 without a database: the exported workbook (sheets, numbers as numbers, live formulas only where they
/// are exact, formula-injection text kept as text, frozen header, Bangla text), file names, and the date shift of templates.
/// </summary>
public sealed class ExcelAiActionsUnitTests
{
    private static ExportModel Model(bool complete = true) => new(
        new[]
        {
            new ExportTable("Allocation proposal",
                new[]
                {
                    new ExportColumn("line", "Line", "string", null), new ExportColumn("committed", "Committed", "number", "pcs"),
                    new ExportColumn("new_total", "New total", "number", "pcs"), new ExportColumn("window_capacity", "Capacity", "number", "pcs"),
                    new ExportColumn("utilization_pct", "Utilisation", "number", "%"), new ExportColumn("reason", "Reason", "string", null),
                },
                new List<object?[]>
                {
                    new object?[] { "Line A", 2000m, 4320m, 4800m, 90.0m, "=HYPERLINK(\"http://evil.example\",\"click\")" },
                    new object?[] { "Line B", 3960m, 3960m, 3960m, 100.0m, "+1 more" },
                    new object?[] { "লাইন ৩", 0m, 0m, 3000m, 0.0m, "@SUM(1)" },
                },
                new object?[] { null, 5960m, 8280m, 11760m, null, null }, complete, new[] { "-5 pieces short" }, "test source"),
        },
        new[] { "SMV 12 min per piece.", "=1+1 is not a formula here" },
        new[] { ("Highest planned line utilisation", "90%") },
        new[] { new ExportSource("Factory data", "Production plans", "2027-01-04 – 2027-01-08") },
        new[] { ("Run", "abc"), ("Question", "-what if?") });

    private static (SpreadsheetDocument Doc, WorkbookPart Part) Open(byte[] bytes)
    {
        var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        return (doc, doc.WorkbookPart!);
    }

    private static Worksheet Sheet(WorkbookPart wb, string name) =>
        ((WorksheetPart)wb.GetPartById(wb.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name).Id!)).Worksheet;

    private static Cell CellAt(Worksheet ws, string reference) => ws.Descendants<Cell>().Single(c => c.CellReference == reference);

    private static string Text(Cell c) => c.InlineString?.InnerText ?? "";

    [Fact]
    public void The_workbook_has_the_four_kinds_of_sheet_and_a_frozen_header()
    {
        var (doc, wb) = Open(ExcelAiWorkbook.Build(Model()));
        using (doc)
        {
            Assert.Equal(new[] { "Result", "Assumptions & Rules", "Sources & Freshness", "Run Info" }, wb.Workbook.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value));
            var result = Sheet(wb, "Result");
            var pane = result.Descendants<Pane>().Single();
            Assert.Equal(PaneStateValues.Frozen, pane.State!.Value);
            Assert.Equal("A2", pane.TopLeftCell!.Value);
            Assert.Equal("Committed (pcs)", Text(CellAt(result, "B1")));
            Assert.Equal("লাইন ৩", Text(CellAt(result, "A4")));
            // The font has Bangla glyphs.
            Assert.All(wb.WorkbookStylesPart!.Stylesheet.Fonts!.Elements<Font>(), f => Assert.Equal(ExcelAiWorkbook.Font, f.GetFirstChild<FontName>()!.Val!.Value));
        }
    }

    [Fact]
    public void Numbers_are_numbers_and_formulas_appear_only_where_they_are_exact()
    {
        var (doc, wb) = Open(ExcelAiWorkbook.Build(Model()));
        using (doc)
        {
            var ws = Sheet(wb, "Result");
            Assert.Equal("2000", CellAt(ws, "B2").CellValue!.Text);
            Assert.Null(CellAt(ws, "B2").DataType);                          // numeric cell
            // Utilisation = new total ÷ capacity × 100: 4,320 ÷ 4,800 = 90.0, live.
            Assert.Equal("ROUND(C2/D2*100,1)", CellAt(ws, "E2").CellFormula!.Text);
            Assert.Equal("90.0", CellAt(ws, "E2").CellValue!.Text);
            // Totals are SUM formulas when they are exactly the rows' sum: 2,000 + 3,960 + 0 = 5,960.
            Assert.Equal("SUM(B2:B4)", CellAt(ws, "B5").CellFormula!.Text);
            Assert.Equal("5960", CellAt(ws, "B5").CellValue!.Text);
            // 4,800 + 3,960 + 3,000 = 11,760: also exact.
            Assert.Equal("SUM(D2:D4)", CellAt(ws, "D5").CellFormula!.Text);
            Assert.Equal("Total", Text(CellAt(ws, "A5")));
        }
        // A table with rows left out: totals are written as values, never as a SUM of the rows shown.
        var (doc2, wb2) = Open(ExcelAiWorkbook.Build(Model(complete: false)));
        using (doc2)
        {
            var ws = Sheet(wb2, "Result");
            Assert.Null(CellAt(ws, "B5").CellFormula);
            Assert.Equal("5960", CellAt(ws, "B5").CellValue!.Text);
        }
    }

    [Fact]
    public void Text_that_looks_like_a_formula_is_written_as_quoted_text_and_never_evaluated()
    {
        var (doc, wb) = Open(ExcelAiWorkbook.Build(Model()));
        using (doc)
        {
            var quoted = wb.WorkbookStylesPart!.Stylesheet.CellFormats!.Elements<CellFormat>().ToList();
            void IsText(Cell c, string expected)
            {
                Assert.Equal(CellValues.InlineString, c.DataType!.Value);
                Assert.Null(c.CellFormula);
                Assert.Equal(expected, Text(c));
                Assert.True(quoted[(int)c.StyleIndex!.Value].QuotePrefix?.Value == true, $"{c.CellReference} is not quote-prefixed");
            }
            var ws = Sheet(wb, "Result");
            IsText(CellAt(ws, "F2"), "=HYPERLINK(\"http://evil.example\",\"click\")");
            IsText(CellAt(ws, "F3"), "+1 more");
            IsText(CellAt(ws, "F4"), "@SUM(1)");
            IsText(ws.Descendants<Cell>().Single(c => Text(c) == "-5 pieces short"), "-5 pieces short");
            IsText(Sheet(wb, "Assumptions & Rules").Descendants<Cell>().Single(c => Text(c).StartsWith("=1+1")), "=1+1 is not a formula here");
            IsText(Sheet(wb, "Run Info").Descendants<Cell>().Single(c => Text(c) == "-what if?"), "-what if?");
            // No formula anywhere except the server's own SUM/ROUND.
            Assert.All(wb.WorksheetParts.SelectMany(p => p.Worksheet.Descendants<CellFormula>()), f => Assert.Matches(@"^(SUM|ROUND)\(", f.Text));
            // Plain text is not quote-prefixed.
            Assert.False(quoted[(int)CellAt(ws, "A2").StyleIndex!.Value].QuotePrefix?.Value == true);
        }
        Assert.True(ExcelAiWorkbook.LooksLikeFormula("\tcmd"));
        Assert.False(ExcelAiWorkbook.LooksLikeFormula("Line A"));
    }

    [Fact]
    public void File_names_keep_letters_of_any_script_and_drop_the_rest()
    {
        Assert.Equal("Line_1_2_Q4", ExcelAiActionService.Slug("Line 1 & 2 / Q4?"));
        Assert.Equal("লাইন_১_বিশ্লেষণ", ExcelAiActionService.Slug("লাইন ১ বিশ্লেষণ"));
        Assert.Equal("analysis", ExcelAiActionService.Slug("***"));
        Assert.Equal(60, ExcelAiActionService.Slug(new string('a', 200)).Length);
    }

    [Fact]
    public void A_template_moves_every_date_in_its_arguments_and_nothing_else()
    {
        var args = JsonNode.Parse("""{"from":"2027-01-04","to":"2027-01-08","smv":12,"label":"2027-01-04 run","requests":[{"dueDate":"2027-01-31","quantity":10}],"lines":["2027-02-01"]}""")!.AsObject();
        var moved = ExcelAiTemplateService.Shift(args, 7);
        Assert.Equal("2027-01-11", moved["from"]!.GetValue<string>());
        Assert.Equal("2027-01-15", moved["to"]!.GetValue<string>());
        Assert.Equal("2027-02-07", moved["requests"]![0]!["dueDate"]!.GetValue<string>());
        Assert.Equal("2027-02-08", moved["lines"]![0]!.GetValue<string>());
        Assert.Equal("2027-01-04 run", moved["label"]!.GetValue<string>());   // only whole dates move
        Assert.Equal(12, moved["smv"]!.GetValue<int>());
    }
}
