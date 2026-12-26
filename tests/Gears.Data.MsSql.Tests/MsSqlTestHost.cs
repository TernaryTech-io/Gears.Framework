using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.MsSql;

namespace Gears.Data.MsSql.Tests;

/// <summary>The SQL Server data source for the shared test models.</summary>
public class MsSqlTestDb : MsSqlDataSource<MsSqlTestDb, ITestRecord>
{
    public MsSqlTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The SQL Server provider for the shared test models.</summary>
public class MsSqlTestProvider : MsSqlDataSourceProvider<MsSqlTestDb, ITestRecord>
{
    public MsSqlTestProvider(ILogger<MsSqlTestProvider> logger, MsSqlDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The MsSql data source for the external test models (tables it doesn't own).</summary>
public class MsSqlExternalDb : MsSqlDataSource<MsSqlExternalDb, IExternalTestRecord>
{
    public MsSqlExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The MsSql provider for the external test models.</summary>
public class MsSqlExternalProvider : MsSqlDataSourceProvider<MsSqlExternalDb, IExternalTestRecord>
{
    public MsSqlExternalProvider(ILogger<MsSqlExternalProvider> logger, MsSqlDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// The SQL Server the tests run against: <c>TERNARY_MSSQL</c> when set, otherwise LocalDB on
/// Windows, otherwise a SQL Server container.
/// </summary>
public static class MsSqlServer
{
    private const string LocalDb = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";

    public static TestServer Instance { get; } = new("SQL Server", "TERNARY_MSSQL", async () =>
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                await using var connection = new SqlConnection(LocalDb);
                await connection.OpenAsync();
                return LocalDb;
            }
            catch (SqlException)
            {
                // No LocalDB; fall back to a container.
            }
        }
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        return container.GetConnectionString();
    });
}

/// <summary>A host with its own SQL Server database, dropped on dispose.</summary>
public sealed class MsSqlTestHost : ServerTestHost
{
    public MsSqlTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "MsSql";


    public override bool DetectsConcurrencyConflicts => true;

    protected override TestServer Server => MsSqlServer.Instance;

    public override IDataSourceProvider<ITestRecord, Key> Provider => Services.GetRequiredService<MsSqlTestProvider>();

    public override IDataSourceBuilder Builder => Services.GetRequiredService<MsSqlDataSourceBuilder<MsSqlTestDb>>();

    public override IDataSourceBuilder FileStoreBuilder => Services.GetRequiredService<MsSqlDataSourceBuilder<MsSqlFileStore>>();

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => Services.GetRequiredService<MsSqlTestProvider>().OpenDataSource();

    public override IQueryable<Customer> WithOrdersAndLines(IQueryable<Customer> customers)
        => base.WithOrdersAndLines(customers).AsSplitQuery();

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseMsSqlDataSource<ITestRecord>(settings);
        services.UseMsSqlDataSource<IExternalTestRecord>(ExternalSettings(settings));
    }

    public override IDataSourceProvider<IExternalTestRecord, Key> ExternalProvider => Services.GetRequiredService<MsSqlExternalProvider>();

    public override string ExternalTable(string table) => "crm." + table;

    public override IReadOnlyList<string> ExternalTables =>
    [
        "CREATE SCHEMA crm",
        "CREATE TABLE crm.crm_customers (customer_id INT IDENTITY(1,1) NOT NULL PRIMARY KEY, full_name NVARCHAR(100) NOT NULL, email NVARCHAR(200) NULL)",
        "CREATE TABLE crm.crm_countries (code CHAR(2) NOT NULL PRIMARY KEY, name NVARCHAR(100) NOT NULL)",
        "CREATE TABLE crm.crm_tags (tag_id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, label NVARCHAR(100) NOT NULL)",
        "CREATE TABLE crm.crm_order_lines (order_no INT NOT NULL, line_no INT NOT NULL, cust INT NOT NULL REFERENCES crm.crm_customers (customer_id), qty INT NOT NULL, PRIMARY KEY (order_no, line_no))",
        "CREATE VIEW crm.crm_customer_names AS SELECT customer_id, full_name FROM crm.crm_customers"
    ];

    public override void Execute(string sql)
    {
        using var connection = new SqlConnection(Settings.ConnectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    protected override string WithDatabase(string serverConnectionString, string database)
        => new SqlConnectionStringBuilder(serverConnectionString) { InitialCatalog = database }.ConnectionString;

    protected override string DatabaseNameOf(string connectionString)
        => new SqlConnectionStringBuilder(connectionString).InitialCatalog;

    protected override bool DatabaseExists(string database)
    {
        using var connection = OpenMaster();
        using var command = new SqlCommand("SELECT DB_ID(@name)", connection);
        command.Parameters.AddWithValue("@name", database);
        return command.ExecuteScalar() is not (null or DBNull);
    }

    protected override void DropDatabase(string database)
    {
        // Only this database's pool: ClearAllPools would close other tests' connections.
        using (var own = new SqlConnection(WithDatabase(Server.ConnectionString, database)))
            SqlConnection.ClearPool(own);
        using var connection = OpenMaster();
        // Identifiers can't be parameters; the name is generated by the host and bracket-quoted.
        using var command = new SqlCommand(
            $"IF DB_ID(@name) IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END",
            connection);
        command.Parameters.AddWithValue("@name", database);
        command.ExecuteNonQuery();
    }

    private SqlConnection OpenMaster()
    {
        var connection = new SqlConnection(WithDatabase(Settings.ConnectionString, "master"));
        connection.Open();
        return connection;
    }
}
