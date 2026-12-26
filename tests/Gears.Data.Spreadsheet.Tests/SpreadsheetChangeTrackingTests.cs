using ClosedXML.Excel;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Spreadsheet.Tests;

/// <summary>
/// Saves write only changed rows, keep the workbook open between saves, and detect rows changed
/// in the file since it was loaded, using each record's <see cref="IRecord.TimeStamp"/> row hash.
/// </summary>
public sealed class SpreadsheetChangeTrackingTests : IDisposable
{
    private readonly List<SheetHost> _hosts = [];
    private readonly string _path = Path.Combine(SpreadsheetTestHost.Folder, $"{Guid.NewGuid():N}.xlsx");

    public SpreadsheetChangeTrackingTests()
        => Directory.CreateDirectory(SpreadsheetTestHost.Folder);

    private SheetHost NewHost(Action<SpreadsheetOptions>? options = null)
    {
        var host = new SheetHost(_path, options: options);
        _hosts.Add(host);
        return host;
    }

    private static Product Sample(string name) => new() { Name = name, Price = 10m, Stock = 1, ReleasedOn = new DateOnly(2026, 1, 1) };

    /// <summary>Saves three products (rows 2-4) and returns a fresh host that loaded them.</summary>
    private SheetHost SeededHost(Action<SpreadsheetOptions>? options = null)
    {
        var seed = NewHost();
        seed.Provider.Insert(new[] { "a", "b", "c" }.Select(Sample).ToList());
        seed.Provider.SaveChanges();
        return NewHost(options);
    }

    private Dictionary<string, Product> Products(SheetHost host)
        => host.Provider.Find<Product>(q => q.ToList()).ToDictionary(p => p.Name);

    private void EditWorkbook(Action<IXLWorksheet> edit)
    {
        using var workbook = new XLWorkbook(_path);
        edit(workbook.Worksheet("Products"));
        workbook.Save();
    }

    private string[] Names()
    {
        using var workbook = new XLWorkbook(_path);
        var sheet = workbook.Worksheet("Products");
        return Enumerable.Range(2, sheet.LastRowUsed()!.RowNumber() - 1).Select(r => sheet.Cell(r, 1).GetString()).ToArray();
    }

    [Fact]
    public void Save_LeavesUnchangedRowsExactlyAsTheyAre()
    {
        var host = SeededHost();
        // A hand edit the provider would normalize if it rewrote the row: a number typed as text.
        EditWorkbook(sheet => sheet.Cell(3, 4).Value = "7");
        host.Provider.Reload();

        var products = Products(host);
        Assert.Equal(7, products["b"].Stock);
        products["a"].Stock = 99;
        host.Provider.Update(products["a"]);
        host.Provider.SaveChanges();

        using var workbook = new XLWorkbook(_path);
        var sheet = workbook.Worksheet("Products");
        Assert.Equal(99, sheet.Cell(2, 4).GetValue<int>());
        Assert.Equal(XLDataType.Text, sheet.Cell(3, 4).DataType);
        Assert.True(host.Log.Contains(LogLevel.Information, "Saved 1 changed rows"));
    }

    [Fact]
    public void Save_FindsChangesMadeToFetchedRecordsWithoutUpdate()
    {
        var host = SeededHost();
        Products(host)["b"].Name = "renamed";
        Assert.False(host.Provider.HasChanges);

        host.Provider.SaveChanges();

        Assert.Equal(["a", "renamed", "c"], Names());
    }

    [Fact]
    public void TimeStamp_IsTheRowToken_AndChangesOnlyForRewrittenRows()
    {
        var host = SeededHost();
        var before = Products(host);
        Assert.All(before.Values, p => Assert.IsType<long>(p.TimeStamp));
        var untouched = (long)before["c"].TimeStamp;
        var original = (long)before["a"].TimeStamp;

        before["a"].Stock = 5;
        host.Provider.Update(before["a"]);
        host.Provider.SaveChanges();

        var after = Products(host);
        Assert.NotEqual(original, after["a"].TimeStamp);
        Assert.Equal(untouched, after["c"].TimeStamp);
        // The token is the hash of the row as stored, so a fresh load computes the same value.
        Assert.Equal(after["a"].TimeStamp, Products(NewHost())["a"].TimeStamp);
    }

    [Fact]
    public void Save_ReusesTheOpenWorkbook_UntilTheFileChanges()
    {
        var host = SeededHost();
        var products = Products(host);
        products["a"].Stock = 2;
        host.Provider.Update(products["a"]);
        host.Provider.SaveChanges();
        Assert.True(host.Log.Contains(LogLevel.Information, "cached workbook"));

        EditWorkbook(sheet => sheet.Cell(1, 20).Value = "touched");
        host.Log.Clear();
        products["a"].Stock = 3;
        host.Provider.Update(products["a"]);
        host.Provider.SaveChanges();

        Assert.True(host.Log.Contains(LogLevel.Information, "reread file"));
        using var workbook = new XLWorkbook(_path);
        Assert.Equal("touched", workbook.Worksheet("Products").Cell(1, 20).GetString());
    }

    [Fact]
    public void RowEditedInTheWorkbook_ConflictsWhenItsRecordIsUpdated()
    {
        var host = SeededHost();
        var products = Products(host);
        EditWorkbook(sheet => sheet.Cell(3, 4).Value = 500);

        products["b"].Stock = 2;
        host.Provider.Update(products["b"]);
        var ex = Assert.Throws<SpreadsheetConcurrencyException>(() => host.Provider.SaveChanges());

        var conflict = Assert.Single(ex.Conflicts);
        Assert.Equal("Products", conflict.Sheet);
        Assert.Equal(3, conflict.Row);
        using var workbook = new XLWorkbook(_path);
        Assert.Equal(500, workbook.Worksheet("Products").Cell(3, 4).GetValue<int>());

        host.Provider.Reload();
        Assert.Equal(500, Products(host)["b"].Stock);
    }

    [Fact]
    public void RowEditedInTheWorkbook_IsLeftAlone_WhenItsRecordIsUnchanged()
    {
        var host = SeededHost();
        var products = Products(host);
        EditWorkbook(sheet => sheet.Cell(3, 1).Value = "edited in excel");

        products["c"].Stock = 9;
        host.Provider.Update(products["c"]);
        host.Provider.SaveChanges();

        Assert.Equal(["a", "edited in excel", "c"], Names());
        Assert.True(host.Log.Contains(LogLevel.Warning, "changed in the workbook"));
    }

    [Fact]
    public void RowsMovedInTheWorkbook_AreFoundAgain()
    {
        var host = SeededHost();
        var products = Products(host);
        // Someone inserts a row above the data and moves everything down.
        EditWorkbook(sheet =>
        {
            sheet.Row(2).InsertRowsAbove(1);
            sheet.Cell(2, 1).Value = "inserted";
        });

        host.Provider.Delete<Product>(products["a"].Id);
        products["c"].Name = "c2";
        host.Provider.Update(products["c"]);
        host.Provider.SaveChanges();

        Assert.Equal(["inserted", "b", "c2"], Names());
    }

    [Fact]
    public void DeletingARowEditedInTheWorkbook_Conflicts()
    {
        var host = SeededHost();
        var products = Products(host);
        EditWorkbook(sheet => sheet.Cell(2, 1).Value = "keep me");

        host.Provider.Delete<Product>(products["a"].Id);

        var ex = Assert.Throws<SpreadsheetConcurrencyException>(() => host.Provider.SaveChanges());
        Assert.Contains("deleted", Assert.Single(ex.Conflicts).Reason);
        Assert.Equal(["keep me", "b", "c"], Names());
    }

    [Fact]
    public void UpdateFromAStaleCopy_Conflicts()
    {
        var host = SeededHost();
        var live = Products(host)["a"];
        // A client read the record (e.g. through the API), keeping its TimeStamp.
        var copy = new Product { Id = live.Id, Name = "a", Price = live.Price, Stock = live.Stock, ReleasedOn = live.ReleasedOn, TimeStamp = live.TimeStamp };

        live.Stock = 2;
        host.Provider.Update(live);
        host.Provider.SaveChanges();

        copy.Stock = 3;
        host.Provider.Update(copy);
        var ex = Assert.Throws<SpreadsheetConcurrencyException>(() => host.Provider.SaveChanges());
        Assert.Contains("TimeStamp", Assert.Single(ex.Conflicts).Reason);
    }

    [Fact]
    public void WithoutConflictDetection_RowsAreOverwrittenByPosition()
    {
        var host = SeededHost(o => o.DetectConflicts = false);
        var products = Products(host);
        EditWorkbook(sheet => sheet.Cell(3, 4).Value = 500);

        products["b"].Stock = 2;
        host.Provider.Update(products["b"]);
        host.Provider.SaveChanges();

        using var workbook = new XLWorkbook(_path);
        Assert.Equal(2, workbook.Worksheet("Products").Cell(3, 4).GetValue<int>());
    }

    [Fact]
    public void WithoutKeepingTheWorkbookOpen_EverySaveRereadsTheFile()
    {
        var host = SeededHost(o => o.KeepWorkbookOpen = false);
        var products = Products(host);
        products["a"].Stock = 2;
        host.Provider.Update(products["a"]);
        host.Provider.SaveChanges();

        Assert.True(host.Log.Contains(LogLevel.Information, "reread file"));
        Assert.Equal(2, Products(NewHost())["a"].Stock);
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
