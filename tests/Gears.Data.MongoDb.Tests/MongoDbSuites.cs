using Microsoft.Extensions.Logging;

namespace Gears.Data.MongoDb.Tests;

// The shared suites, run against MongoDb.

public class MongoDbBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbExternalDocumentTests : ExternalDocumentTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbPerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}

public class MongoDbFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new MongoDbTestHost(configure, minimumLevel);
}
