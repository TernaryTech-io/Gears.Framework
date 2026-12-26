using Microsoft.Extensions.Logging;

namespace Gears.Data.Snowflake.Tests;

public class SnowflakeBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}

public class SnowflakeDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}

public class SnowflakeRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}

public class SnowflakeProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}

public class SnowflakeExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}

public class SnowflakePerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new SnowflakeTestHost(configure, minimumLevel);
}
