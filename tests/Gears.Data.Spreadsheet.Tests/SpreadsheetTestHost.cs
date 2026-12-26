using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Spreadsheet.Tests;

/// <summary>The spreadsheet data source for the shared test models.</summary>
public class TestWorkbook : SpreadsheetDataSource<ITestRecord>
{
    public TestWorkbook(DatabaseSettings settings, ILogger logger, WorkbookDatabase<ITestRecord> database)
        : base(settings, logger, database)
    {
    }
}

/// <summary>The spreadsheet provider for the shared test models.</summary>
public class TestWorkbookProvider : SpreadsheetDataSourceProvider<TestWorkbook, ITestRecord>
{
    public TestWorkbookProvider(ILogger<TestWorkbookProvider> logger, SpreadsheetDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// A spreadsheet host backed by its own workbook in a temp folder, deleted on dispose. It uses
/// <c>AutoSave=true</c>, so every provider call persists the way the EF-backed sources do.
/// </summary>
public sealed class SpreadsheetTestHost : ProviderTestHost
{
    /// <summary>The folder every test workbook is created in.</summary>
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "gears-data-tests", "spreadsheet");

    public SpreadsheetTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "Spreadsheet";

    public override IDataSourceProvider<ITestRecord, Key> Provider => WorkbookProvider;

    public TestWorkbookProvider WorkbookProvider => Services.GetRequiredService<TestWorkbookProvider>();

    public override IDataSourceBuilder Builder => WorkbookBuilder;

    public SpreadsheetDataSourceBuilder<TestWorkbook> WorkbookBuilder => Services.GetRequiredService<SpreadsheetDataSourceBuilder<TestWorkbook>>();

    public override IDataSourceBuilder? FileStoreBuilder => null;

    public override bool TracksChanges => false;

    public override bool LogsCommands => false;

    public override bool GeneratesSql => false;

    /// <summary>The workbook's full path.</summary>
    public string WorkbookPath => WorkbookBuilder.WorkbookPath;

    public override bool StoreExists => File.Exists(WorkbookPath);

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => WorkbookProvider.OpenDataSource();

    protected override DatabaseSettings CreateSettings()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{Guid.NewGuid():N}.xlsx");
        return new DatabaseSettings()
            .UseConnection($"Filename={path};AutoSave=true")
            .UseNewDatabase();
    }

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
        => services.UseSpreadsheetDataSource<ITestRecord>(settings);

    public override void Dispose()
    {
        var path = new SpreadsheetConnectionString(Settings.ConnectionString).File.FullName;
        base.Dispose();
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Left for the OS temp cleanup.
        }
    }
}
