using Microsoft.Extensions.Logging;

namespace Gears.Data.MsSql.Tests;

// The shared suites, run against MsSql.

public class MsSqlBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}

public class MsSqlFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MsSqlTestHost(configure, minimumLevel);
}
