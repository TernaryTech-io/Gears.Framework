using DuckDB.NET.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.DuckDb.Tests;

public sealed class DuckDbTestDb : DuckDbDataSource<DuckDbTestDb, ITestRecord>
{
    public DuckDbTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public sealed class DuckDbTestProvider : DuckDbDataSourceProvider<DuckDbTestDb, ITestRecord>
{
    public DuckDbTestProvider(ILogger<DuckDbTestProvider> logger, DuckDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

public sealed class DuckDbExternalDb : DuckDbDataSource<DuckDbExternalDb, IExternalTestRecord>
{
    public DuckDbExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public sealed class DuckDbExternalProvider
    : DuckDbDataSourceProvider<DuckDbExternalDb, IExternalTestRecord>
{
    public DuckDbExternalProvider(ILogger<DuckDbExternalProvider> logger, DuckDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

public sealed class DuckDbTestHost : ProviderTestHost
{
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "gears-data-tests", "duckdb");

    public DuckDbTestHost(
        Action<DatabaseSettings>? configure = null,
        LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "DuckDb";


    public override bool DetectsConcurrencyConflicts => true;

    public override IDataSourceProvider<ITestRecord, Key> Provider
        => Services.GetRequiredService<DuckDbTestProvider>();

    public override IDataSourceBuilder Builder
        => Services.GetRequiredService<DuckDbDataSourceBuilder<DuckDbTestDb>>();

    public override IDataSourceBuilder? FileStoreBuilder => null;

    public string DatabasePath
        => Services.GetRequiredService<DuckDbDataSourceBuilder<DuckDbTestDb>>().DatabaseFilePath!;

    public override bool StoreExists => File.Exists(DatabasePath);

    public override bool CascadesDeletesInDatabase => false;

    public override bool SupportsDetachingDependents => false;

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource()
        => Services.GetRequiredService<DuckDbTestProvider>().OpenDataSource();

    protected override DatabaseSettings CreateSettings()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{Guid.NewGuid():N}.duckdb");
        return new DatabaseSettings()
            .UseConnection($"Data Source={path}")
            .UseNewDatabase();
    }

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseDuckDbDataSource<ITestRecord>(settings, ConfigureTest);
        services.UseDuckDbDataSource<IExternalTestRecord>(ExternalSettings(settings), ConfigureTest);
    }

    /// <summary>
    /// A settings switch for tests that prove a path is async end to end: any synchronous
    /// <c>SaveChanges</c> (such as one left for <c>Dispose</c>) then throws.
    /// </summary>
    public const string RefuseSyncSaves = "Tests.RefuseSyncSaves";

    private static void ConfigureTest(DatabaseSettings settings, DbContextOptionsBuilder options)
    {
        if (settings.AdditionalProperties.ContainsKey(RefuseSyncSaves))
            options.AddInterceptors(new SyncSaveRefusal());
    }

    private sealed class SyncSaveRefusal : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> SavingChanges(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result)
            => throw new InvalidOperationException("A synchronous SaveChanges ran on an async path.");
    }

    public override IDataSourceProvider<IExternalTestRecord, Key> ExternalProvider
        => Services.GetRequiredService<DuckDbExternalProvider>();

    public override string ExternalTable(string table)
        => "crm." + table;

    public override IReadOnlyList<string> ExternalTables =>
    [
        "CREATE SCHEMA crm",
        "CREATE SEQUENCE crm_customer_id_seq",
        "CREATE TABLE crm.crm_customers (customer_id INTEGER DEFAULT nextval('crm_customer_id_seq') NOT NULL PRIMARY KEY, full_name VARCHAR NOT NULL, email VARCHAR NULL)",
        "CREATE TABLE crm.crm_countries (code VARCHAR(2) NOT NULL PRIMARY KEY, name VARCHAR NOT NULL)",
        "CREATE TABLE crm.crm_tags (tag_id UUID NOT NULL PRIMARY KEY, label VARCHAR NOT NULL)",
        "CREATE TABLE crm.crm_order_lines (order_no INTEGER NOT NULL, line_no INTEGER NOT NULL, cust INTEGER NOT NULL REFERENCES crm.crm_customers (customer_id), qty INTEGER NOT NULL, PRIMARY KEY (order_no, line_no))",
        "CREATE VIEW crm.crm_customer_names AS SELECT customer_id, full_name FROM crm.crm_customers"
    ];

    public override void Execute(string sql)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public DuckDBConnection OpenConnection()
    {
        var connection = new DuckDBConnection(Settings.ConnectionString);
        connection.Open();
        return connection;
    }

    public override void Dispose()
    {
        string? path = null;
        try
        {
            path = DatabasePath;
        }
        catch (Exception)
        {
        }
        base.Dispose();
        if (path is null)
            return;
        foreach (var file in new[] { path, path + ".wal", path + "-wal" })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
            }
        }
    }
}
