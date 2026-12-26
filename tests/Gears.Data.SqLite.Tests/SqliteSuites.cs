using Microsoft.Extensions.Logging;

namespace Gears.Data.Sqlite.Tests;

// The shared suites, run against SQLite.

public class SqliteBuilderTests : BuilderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteDataSourceTests : DataSourceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteRelationshipTests : RelationshipTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteProviderTests : ProviderTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteFileStoreTests : FileStoreTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqlitePerformanceTests : PerformanceTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteExternalRecordTests : ExternalRecordTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteDatabaseStorageTests : DatabaseStorageTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

public class SqliteFileCatalogTests : FileCatalogTestsBase
{
    protected override ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel) => new SqliteTestHost(configure, minimumLevel);
}

// The test storage with folders keeps the storage contract (it's provider-neutral, so it runs here only).
public class MemoryStorageContractTests : StorageProviderTestsBase
{
    private readonly MemoryStorageProvider _storage = new();
    protected override IStorageProvider Storage => _storage;
    protected override string UnknownId => "/nothing-here.bin";
}

// The folder storage is provider-neutral too, so its suites run here only.
public class PathStorageTests : PathStorageTestsBase;

public class UncPathStorageTests : UncPathStorageTestsBase;
