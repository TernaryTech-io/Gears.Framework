using Microsoft.Extensions.Logging;

namespace Gears.Data.LiteDb.Tests;

// The shared suites, run against LiteDb.

public class LiteDbBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbExternalDocumentTests : ExternalDocumentTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}

public class LiteDbFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new LiteDbTestHost(configure, minimumLevel);
}
