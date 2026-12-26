using Microsoft.Extensions.Logging;

namespace Gears.Data.Cosmos.Tests;

public sealed class CosmosBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new CosmosTestHost(configure, minimumLevel);
}

public sealed class CosmosDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new CosmosTestHost(configure, minimumLevel);
}

public sealed class CosmosRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new CosmosTestHost(configure, minimumLevel);
}

public sealed class CosmosProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new CosmosTestHost(configure, minimumLevel);
}

public sealed class CosmosPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        => new CosmosTestHost(configure, minimumLevel);
}
