using Microsoft.Extensions.Logging;

namespace Gears.Data.MySql.Tests;

// The shared suites, run against MySql.

public class MySqlBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}

public class MySqlFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MySqlTestHost(configure, minimumLevel);
}
