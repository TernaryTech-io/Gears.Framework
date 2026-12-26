using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Sqlite.Tests;

/// <summary>The SQLite data source for the shared test models.</summary>
public class SqliteTestDb : SqliteDataSource<SqliteTestDb, ITestRecord>
{
    public SqliteTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The SQLite provider for the shared test models.</summary>
public class SqliteTestProvider : SqliteProvider<SqliteTestDb, ITestRecord>
{
    public SqliteTestProvider(ILogger<SqliteTestProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The Sqlite data source for the external test models (tables it doesn't own).</summary>
public class SqliteExternalDb : SqliteDataSource<SqliteExternalDb, IExternalTestRecord>
{
    public SqliteExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The Sqlite provider for the external test models.</summary>
public class SqliteExternalProvider : SqliteProvider<SqliteExternalDb, IExternalTestRecord>
{
    public SqliteExternalProvider(ILogger<SqliteExternalProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// A SQLite host backed by its own database file in a temp folder, deleted on dispose.
/// </summary>
public sealed class SqliteTestHost : ProviderTestHost
{
    /// <summary>The folder every test database file is created in.</summary>
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "gears-data-tests", "sqlite");

    public SqliteTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "Sqlite";

    public override IDataSourceProvider<ITestRecord, Key> Provider => SqliteProvider;

    public SqliteTestProvider SqliteProvider => Services.GetRequiredService<SqliteTestProvider>();

    public override IDataSourceBuilder Builder => SqliteBuilder;

    public SqliteDataSourceBuilder<SqliteTestDb> SqliteBuilder => Services.GetRequiredService<SqliteDataSourceBuilder<SqliteTestDb>>();

    public override IDataSourceBuilder FileStoreBuilder => Services.GetRequiredService<SqliteDataSourceBuilder<SqliteFileStore>>();

    /// <summary>The database file's full path.</summary>
    public string DatabasePath => SqliteBuilder.DatabaseFilePath!;

    public override bool StoreExists => File.Exists(DatabasePath);

    public override IQueryable<Customer> WithOrdersAndLines(IQueryable<Customer> customers)
        => base.WithOrdersAndLines(customers).AsSplitQuery();

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => SqliteProvider.OpenDataSource();

    /// <summary>Opens a raw connection to the database file, for checks below the EF layer.</summary>
    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(Settings.ConnectionString);
        connection.Open();
        return connection;
    }

    protected override DatabaseSettings CreateSettings()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{Guid.NewGuid():N}.db");
        return new DatabaseSettings()
            .UseConnection($"Data Source={path};Foreign Keys=True")
            .UseNewDatabase();
    }

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseSqliteDataSource<ITestRecord>(settings);
        services.UseSqliteDataSource<IExternalTestRecord>(ExternalSettings(settings));
    }

    public override IDataSourceProvider<IExternalTestRecord, Key> ExternalProvider => Services.GetRequiredService<SqliteExternalProvider>();

    public override IReadOnlyList<string> ExternalTables =>
    [
        "CREATE TABLE crm_customers (customer_id INTEGER PRIMARY KEY AUTOINCREMENT, full_name TEXT NOT NULL, email TEXT NULL)",
        "CREATE TABLE crm_countries (code TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL)",
        "CREATE TABLE crm_tags (tag_id TEXT NOT NULL PRIMARY KEY, label TEXT NOT NULL)",
        "CREATE TABLE crm_order_lines (order_no INTEGER NOT NULL, line_no INTEGER NOT NULL, cust INTEGER NOT NULL REFERENCES crm_customers (customer_id), qty INTEGER NOT NULL, PRIMARY KEY (order_no, line_no))",
        "CREATE VIEW crm_customer_names AS SELECT customer_id, full_name FROM crm_customers"
    ];

    public override void Execute(string sql)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Releases the pooled connections to this host's database file only.
    /// <see cref="SqliteConnection.ClearAllPools"/> would close other tests' connections too.
    /// </summary>
    public void ClearPool()
    {
        using var own = new SqliteConnection(Settings.ConnectionString);
        SqliteConnection.ClearPool(own);
    }

    public override void Dispose()
    {
        string? path = null;
        try
        {
            path = DatabasePath;
        }
        catch (ObjectDisposedException)
        {
        }
        base.Dispose();
        ClearPool();
        if (path == null)
            return;
        foreach (var file in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Left for the OS temp cleanup; another test may still hold a pooled handle.
            }
        }
    }
}
