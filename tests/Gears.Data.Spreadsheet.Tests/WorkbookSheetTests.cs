using ClosedXML.Excel;

namespace Gears.Data.Spreadsheet.Tests;

/// <summary>Reading a sheet without a record type: where its data sits, its headers and its data rows.</summary>
public sealed class WorkbookSheetTests
{
    [Fact]
    public void A_plain_sheet_is_read_from_its_header_row_and_used_cells()
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.AddWorksheet("People");
        worksheet.Cell(1, 1).Value = "Staff list";
        worksheet.Cell(3, 2).Value = "Name";
        worksheet.Cell(3, 4).Value = "Joined";
        worksheet.Cell(4, 2).Value = "Ada";
        worksheet.Cell(4, 4).Value = new DateTime(2026, 1, 5);
        worksheet.Cell(5, 3).Value = "   ";
        worksheet.Cell(6, 2).Value = "Alan";

        var sheet = WorkbookSheet.Locate(worksheet, headerRow: 3);

        Assert.Equal("People", sheet.Name);
        Assert.Null(sheet.Table);
        Assert.Equal((3, 2, 4, 6), (sheet.HeaderRow, sheet.FirstColumn, sheet.LastColumn, sheet.LastRow));
        Assert.Equal(["Name", "", "Joined"], sheet.Headers);
        // Row 5 has only whitespace, so it's blank.
        Assert.Equal([4, 6], sheet.DataRows());
        Assert.Equal([4], sheet.DataRows([2]));
        Assert.Equal("Ada", sheet.Value(4, 0).GetText());
        Assert.Equal(new DateTime(2026, 1, 5), sheet.Value(4, 2).GetDateTime());
    }

    [Fact]
    public void An_excel_table_bounds_the_data()
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.AddWorksheet("Orders");
        worksheet.Cell(2, 3).Value = "Number";
        worksheet.Cell(2, 4).Value = "Total";
        worksheet.Cell(3, 3).Value = 1;
        worksheet.Cell(3, 4).Value = 9.5;
        worksheet.Range(2, 3, 3, 4).CreateTable("tbl_Orders");
        worksheet.Cell(10, 1).Value = "A note below the table";

        var sheet = WorkbookSheet.Locate(worksheet, headerRow: 1);

        Assert.Equal("tbl_Orders", sheet.Table?.Name);
        Assert.Equal((2, 3, 4), (sheet.HeaderRow, sheet.FirstColumn, sheet.LastColumn));
        Assert.Equal(["Number", "Total"], sheet.Headers);
        Assert.Equal([3], sheet.DataRows());
    }

    [Fact]
    public void A_file_that_is_not_a_workbook_is_refused()
        => Assert.Throws<SpreadsheetException>(() => WorkbookSheet.Open(new MemoryStream("Name;Email\n"u8.ToArray())));
}
