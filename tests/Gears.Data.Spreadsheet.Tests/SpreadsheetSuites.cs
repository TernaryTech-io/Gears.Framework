using Microsoft.Extensions.Logging;

namespace Gears.Data.Spreadsheet.Tests;

// The shared suites that apply to an in-memory, file-backed store, run against a workbook.
// There are no relationships, file store or performance runs here: sheets store flat records.

public class SpreadsheetBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SpreadsheetTestHost(configure, minimumLevel);
}

public class SpreadsheetDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SpreadsheetTestHost(configure, minimumLevel);
}

public class SpreadsheetProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SpreadsheetTestHost(configure, minimumLevel);
}
