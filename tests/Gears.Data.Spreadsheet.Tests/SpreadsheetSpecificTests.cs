using ClosedXML.Excel;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Spreadsheet.Tests;

/// <summary>
/// Spreadsheet behavior the shared suites don't cover: the builder's layout, typed cells, saving
/// into hand-made workbooks without disturbing them, and the connection-string options.
/// </summary>
public sealed class SpreadsheetSpecificTests : IDisposable
{
    private readonly List<SheetHost> _hosts = [];
    private readonly string _path = Path.Combine(SpreadsheetTestHost.Folder, $"{Guid.NewGuid():N}.xlsx");

    public SpreadsheetSpecificTests()
        => Directory.CreateDirectory(SpreadsheetTestHost.Folder);

    private SheetHost NewHost(string extraConnection = "", Action<DatabaseSettings>? configure = null, string? path = null)
    {
        var host = new SheetHost(path ?? _path, extraConnection, configure);
        _hosts.Add(host);
        return host;
    }

    private static Product SampleProduct(string name = "Widget") => new()
    {
        Name = name,
        Category = Category.Software,
        Price = 1234.56m,
        Stock = 42,
        Active = true,
        ReleasedOn = new DateOnly(2026, 3, 14),
        RestockAt = new TimeOnly(9, 30),
        LastSold = new DateTime(2026, 10, 1, 17, 45, 0),
        Sku = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301"),
        Margin = 0.375,
        Rating = null
    };

    [Fact]
    public void Builder_LaysOutSheets_WithTablesFormatsAndDropdowns()
    {
        var host = NewHost();
        Assert.True(host.Builder.CreateDatabase(false).IsSuccess);

        using var workbook = new XLWorkbook(_path);
        var sheet = workbook.Worksheet("Products");
        Assert.True(workbook.TryGetWorksheet("Suppliers", out _));
        Assert.Equal(
            ["Product Name", "Category", "Price", "Stock", "Active", "ReleasedOn", "RestockAt", "LastSold", "Sku", "Margin", "Rating"],
            Enumerable.Range(1, 11).Select(c => sheet.Cell(1, c).GetString()));
        Assert.Equal("", sheet.Cell(1, 12).GetString());

        var table = Assert.Single(sheet.Tables);
        Assert.Equal("tbl_Products", table.Name);
        Assert.Equal("#,##0.00", sheet.Column(3).Style.NumberFormat.Format);
        Assert.Equal("yyyy-mm-dd", sheet.Column(6).Style.NumberFormat.Format);
        Assert.Equal("0.0%", sheet.Column(10).Style.NumberFormat.Format);
        Assert.Equal("@", sheet.Column(1).Style.NumberFormat.Format);
        Assert.Equal(1, sheet.SheetView.SplitRow);

        var lists = sheet.DataValidations.Select(v => v.MinValue).ToList();
        Assert.Contains("\"Hardware,Software,Services\"", lists);
        Assert.Contains("\"TRUE,FALSE\"", lists);
    }

    [Fact]
    public void Records_RoundTrip_AsTypedCells()
    {
        var product = SampleProduct();
        var writer = NewHost();
        writer.Provider.Insert(product);
        writer.Provider.SaveChanges();

        using (var workbook = new XLWorkbook(_path))
        {
            var row = workbook.Worksheet("Products").Row(2);
            Assert.Equal(XLDataType.Text, row.Cell(1).DataType);
            Assert.Equal(XLDataType.Text, row.Cell(2).DataType);
            Assert.Equal(XLDataType.Number, row.Cell(3).DataType);
            Assert.Equal(XLDataType.Number, row.Cell(4).DataType);
            Assert.Equal(XLDataType.Boolean, row.Cell(5).DataType);
            Assert.Equal(XLDataType.DateTime, row.Cell(6).DataType);
            Assert.Equal(XLDataType.DateTime, row.Cell(8).DataType);
            Assert.Equal(XLDataType.Text, row.Cell(9).DataType);
            Assert.Equal(XLDataType.Blank, row.Cell(11).DataType);
        }

        var read = Assert.Single(NewHost().Provider.Find<Product>(q => q.ToList()));
        Assert.Equal(product.Name, read.Name);
        Assert.Equal(product.Category, read.Category);
        Assert.Equal(product.Price, read.Price);
        Assert.Equal(product.Stock, read.Stock);
        Assert.Equal(product.Active, read.Active);
        Assert.Equal(product.ReleasedOn, read.ReleasedOn);
        Assert.Equal(product.RestockAt, read.RestockAt);
        Assert.Equal(product.LastSold, read.LastSold);
        Assert.Equal(product.Sku, read.Sku);
        Assert.Equal(product.Margin, read.Margin);
        Assert.Null(read.Rating);
        Assert.False(read.Id.IsNull);
    }

    [Fact]
    public void Save_UpdatesRowsInPlace_KeepingUnmappedColumnsAndFormatting()
    {
        var first = NewHost();
        first.Provider.Insert(new[] { "one", "two", "three" }.Select(n => SampleProduct(n)).ToList());
        first.Provider.SaveChanges();

        // Someone adds a notes column beside the data and highlights a cell.
        using (var workbook = new XLWorkbook(_path))
        {
            var sheet = workbook.Worksheet("Products");
            sheet.Cell(1, 13).Value = "Notes";
            for (int row = 2; row <= 4; row++)
                sheet.Cell(row, 13).Value = $"note-{sheet.Cell(row, 1).GetString()}";
            sheet.Cell(4, 3).Style.Fill.BackgroundColor = XLColor.Yellow;
            workbook.Save();
        }

        var second = NewHost();
        var products = second.Provider.Find<Product>(q => q.ToList()).ToDictionary(p => p.Name);
        second.Provider.Delete<Product>(products["one"].Id);
        products["two"].Stock = 7;
        second.Provider.Update(products["two"]);
        second.Provider.Insert(SampleProduct("four"));
        second.Provider.SaveChanges();

        using var saved = new XLWorkbook(_path);
        var result = saved.Worksheet("Products");
        Assert.Equal(["two", "three", "four"], Enumerable.Range(2, 3).Select(r => result.Cell(r, 1).GetString()));
        Assert.Equal(["note-two", "note-three", ""], Enumerable.Range(2, 3).Select(r => result.Cell(r, 13).GetString()));
        Assert.Equal(7, result.Cell(2, 4).GetValue<int>());
        Assert.Equal(XLColor.Yellow, result.Cell(3, 3).Style.Fill.BackgroundColor);
        Assert.Equal("A1:K4", result.Tables.Single().RangeAddress.ToString());
    }

    [Fact]
    public void Save_LeavesRowsAddedSinceLoad()
    {
        var host = NewHost();
        host.Provider.Insert(SampleProduct("loaded"));
        host.Provider.SaveChanges();
        host.Provider.Reload();

        using (var workbook = new XLWorkbook(_path))
        {
            var sheet = workbook.Worksheet("Products");
            sheet.Cell(3, 1).Value = "external";
            workbook.Save();
        }

        host.Provider.Insert(SampleProduct("mine"));
        host.Provider.SaveChanges();

        using var saved = new XLWorkbook(_path);
        var sheetAfter = saved.Worksheet("Products");
        Assert.Equal(["loaded", "external", "mine"], Enumerable.Range(2, 3).Select(r => sheetAfter.Cell(r, 1).GetString()));
    }

    [Fact]
    public void HandMadeWorkbook_WithTitleRows_ReadsTextAndOutOfOrderColumns()
    {
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Products");
            sheet.Cell(1, 1).Value = "Inventory report";
            string[] headers = ["Stock", "product name", "Price", "Category", "ReleasedOn", "Active", "Unrelated"];
            for (int c = 0; c < headers.Length; c++)
                sheet.Cell(3, c + 1).Value = headers[c];
            sheet.Cell(4, 1).Value = "7";            // number typed as text
            sheet.Cell(4, 2).Value = "Gadget";
            sheet.Cell(4, 3).Value = 19.99;
            sheet.Cell(4, 4).Value = "hardware";     // enum name, wrong case
            sheet.Cell(4, 5).Value = new DateTime(2025, 12, 1);
            sheet.Cell(4, 6).Value = true;
            sheet.Cell(4, 7).Value = "ignored";
            workbook.SaveAs(_path);
        }

        var host = NewHost(";HeaderRow=3");
        var product = Assert.Single(host.Provider.Find<Product>(q => q.ToList()));
        Assert.Equal("Gadget", product.Name);
        Assert.Equal(7, product.Stock);
        Assert.Equal(19.99m, product.Price);
        Assert.Equal(Category.Hardware, product.Category);
        Assert.Equal(new DateOnly(2025, 12, 1), product.ReleasedOn);
        Assert.True(product.Active);
        Assert.Equal(Guid.Empty, product.Sku);
        Assert.True(host.Log.Contains(LogLevel.Warning, "Sku"));
    }

    [Fact]
    public void UnconvertibleCell_ReportsSheetCellAndColumn()
    {
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Products");
            sheet.Cell(1, 1).Value = "Product Name";
            sheet.Cell(1, 2).Value = "Stock";
            sheet.Cell(2, 1).Value = "Widget";
            sheet.Cell(2, 2).Value = "lots";
            workbook.SaveAs(_path);
        }

        var host = NewHost();
        var ex = Assert.Throws<SpreadsheetException>(() => host.Provider.Find<Product>(q => q.ToList()));
        Assert.Contains("'Products'", ex.Message);
        Assert.Contains("B2", ex.Message);
        Assert.Contains("Stock", ex.Message);
    }

    [Fact]
    public void UpdateTables_AppendsMissingColumns_KeepingData()
    {
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Products");
            sheet.Cell(1, 1).Value = "Product Name";
            sheet.Cell(1, 2).Value = "Price";
            sheet.Cell(2, 1).Value = "Old";
            sheet.Cell(2, 2).Value = 5;
            workbook.SaveAs(_path);
        }

        var host = NewHost();
        Assert.True(host.Builder.UpdateTables().IsSuccess);

        using var updated = new XLWorkbook(_path);
        var result = updated.Worksheet("Products");
        Assert.Equal("Category", result.Cell(1, 3).GetString());
        Assert.Equal("Rating", result.Cell(1, 11).GetString());
        Assert.Equal("Old", result.Cell(2, 1).GetString());
        Assert.True(updated.TryGetWorksheet("Suppliers", out _));
    }

    [Fact]
    public void ReadOnly_RefusesWritesAndSaves()
    {
        NewHost().Builder.CreateDatabase(false);
        var host = NewHost(";ReadOnly=true");

        Assert.Throws<ReadOnlyDataSourceException>(() => host.Provider.Insert(SampleProduct()));
        Assert.Throws<SpreadsheetException>(() => host.Provider.SaveChanges());
        Assert.False(host.Builder.DeleteTables().IsSuccess);
        Assert.True(host.Log.Contains(LogLevel.Warning, "read-only"));
    }

    [Fact]
    public void SaveAs_WritesCopy_AndKeepsPendingChanges()
    {
        var copy = Path.Combine(SpreadsheetTestHost.Folder, $"{Guid.NewGuid():N}-copy.xlsx");
        try
        {
            var host = NewHost();
            host.Provider.Insert(SampleProduct());
            host.Provider.SaveAs(copy);

            Assert.False(File.Exists(_path));
            Assert.True(host.Provider.HasChanges);
            Assert.Single(NewHost(path: copy).Provider.Find<Product>(q => q.ToList()));
        }
        finally
        {
            File.Delete(copy);
        }
    }

    [Fact]
    public void WithoutAutoSave_ChangesStayInMemoryUntilSaved()
    {
        var host = NewHost();
        host.Provider.Insert(SampleProduct());
        Assert.False(File.Exists(_path));

        var autoSaving = NewHost(";AutoSave=true", path: Path.ChangeExtension(_path, ".auto.xlsx"));
        try
        {
            autoSaving.Provider.Insert(SampleProduct());
            Assert.True(File.Exists(autoSaving.Path));
            Assert.False(autoSaving.Provider.HasChanges);
        }
        finally
        {
            File.Delete(autoSaving.Path);
        }
    }

    [Fact]
    public void DeleteTables_KeepsSheetsTheDataSourceDoesNotOwn()
    {
        var host = NewHost();
        host.Builder.CreateDatabase(false);
        using (var workbook = new XLWorkbook(_path))
        {
            workbook.AddWorksheet("Summary").Cell(1, 1).Value = "keep me";
            workbook.Save();
        }

        Assert.True(host.Builder.DeleteTables().IsSuccess);

        using var result = new XLWorkbook(_path);
        Assert.Equal(["Summary"], result.Worksheets.Select(w => w.Name));
    }

    [Fact]
    public void GenerateCreateScript_DescribesTheLayout()
    {
        var script = NewHost().Builder.GenerateCreateScript();
        Assert.Contains("Sheet 'Products' (Product), header row 1, table tbl_Products", script);
        Assert.Contains("format \"0.0%\"", script);
        Assert.Contains("list [Hardware, Software, Services]", script);
        Assert.DoesNotContain("Label", script);
    }

    public void Dispose()
    {
        foreach (var host in _hosts)
            host.Dispose();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
        }
    }
}
