using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Spreadsheet.Tests;

// Models for the spreadsheet-specific tests: one column of every supported type, under their own
// record interface so they don't add sheets to the shared suites' workbook.

public interface ISheetRecord : IRecord
{
}

public enum Category
{
    Hardware,
    Software,
    Services
}

[DbTable("Products")]
public class Product : RecordBase, ISheetRecord
{
    [DbColumn("Product Name")]
    public string Name { get; set; } = string.Empty;

    public Category Category { get; set; }

    public decimal Price { get; set; }

    public int Stock { get; set; }

    public bool Active { get; set; }

    public DateOnly ReleasedOn { get; set; }

    public TimeOnly? RestockAt { get; set; }

    public DateTime? LastSold { get; set; }

    public Guid Sku { get; set; }

    [DbColumn(TypeName = "0.0%")]
    public double Margin { get; set; }

    public double? Rating { get; set; }

    /// <summary>Not a column: computed.</summary>
    public string Label => $"{Name} ({Category})";
}

[DbTable("Suppliers")]
public class Supplier : RecordBase, ISheetRecord
{
    public string Name { get; set; } = string.Empty;

    public string Country { get; set; } = string.Empty;
}

public class SheetWorkbook : SpreadsheetDataSource<ISheetRecord>
{
    public SheetWorkbook(DatabaseSettings settings, ILogger logger, WorkbookDatabase<ISheetRecord> database)
        : base(settings, logger, database)
    {
    }
}

public class SheetWorkbookProvider : SpreadsheetDataSourceProvider<SheetWorkbook, ISheetRecord>
{
    public SheetWorkbookProvider(ILogger<SheetWorkbookProvider> logger, SpreadsheetDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// A container for <see cref="ISheetRecord"/> over one workbook. Each instance has its own factory,
/// so a second host on the same file reads it fresh from disk.
/// </summary>
public sealed class SheetHost : IDisposable
{
    private readonly ServiceProvider _services;

    public SheetHost(string path, string extraConnection = "", Action<DatabaseSettings>? configure = null, Action<SpreadsheetOptions>? options = null)
    {
        Path = path;
        Log = new TestLog();
        var settings = new DatabaseSettings()
            .UseConnection($"Filename={path}{extraConnection}")
            .UseNewDatabase();
        configure?.Invoke(settings);
        var services = new ServiceCollection();
        services.AddLogging(b => b.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(Log));
        services.UseSpreadsheetDataSource<ISheetRecord>(settings, (_, o) => options?.Invoke(o));
        _services = services.BuildServiceProvider();
    }

    public string Path { get; }

    public TestLog Log { get; }

    public SheetWorkbookProvider Provider => _services.GetRequiredService<SheetWorkbookProvider>();

    public SpreadsheetDataSourceBuilder<SheetWorkbook> Builder => _services.GetRequiredService<SpreadsheetDataSourceBuilder<SheetWorkbook>>();

    public void Dispose() => _services.Dispose();
}
