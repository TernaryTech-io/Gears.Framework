using Microsoft.Extensions.Logging;

namespace Gears.Data.DuckDb.Tests;

public sealed class DuckDbBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}

public sealed class DuckDbDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}

public sealed class DuckDbRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}

public sealed class DuckDbProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}

public sealed class DuckDbExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}

public sealed class DuckDbPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new DuckDbTestHost(configure, minimumLevel);
}
