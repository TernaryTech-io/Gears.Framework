using Microsoft.Extensions.Logging;

namespace Gears.Data.PgSql.Tests;

// The shared suites, run against PgSql.

public class PgSqlBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}

public class PgSqlFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new PgSqlTestHost(configure, minimumLevel);
}
