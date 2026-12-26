using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using Testcontainers.MySql;

namespace Gears.Data.MySql.Tests;

/// <summary>The MySQL data source for the shared test models.</summary>
public class MySqlTestDb : MySqlDataSource<MySqlTestDb, ITestRecord>
{
    public MySqlTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The MySQL provider for the shared test models.</summary>
public class MySqlTestProvider : MySqlDataSourceProvider<MySqlTestDb, ITestRecord>
{
    public MySqlTestProvider(ILogger<MySqlTestProvider> logger, MySqlDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The MySql data source for the external test models (tables it doesn't own).</summary>
public class MySqlExternalDb : MySqlDataSource<MySqlExternalDb, IExternalTestRecord>
{
    public MySqlExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The MySql provider for the external test models.</summary>
public class MySqlExternalProvider : MySqlDataSourceProvider<MySqlExternalDb, IExternalTestRecord>
{
    public MySqlExternalProvider(ILogger<MySqlExternalProvider> logger, MySqlDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// The MySQL server the tests run against: <c>TERNARY_MYSQL</c> when set, otherwise a container.
/// The connection string's user must be able to create databases.
/// </summary>
public static class MySqlServer
{
    public static TestServer Instance { get; } = new("MySQL", "TERNARY_MYSQL", async () =>
    {
        // Root, so each host can create and drop its own database.
        var container = new MySqlBuilder("mysql:8.4").WithUsername("root").WithPassword("ternary").Build();
        await container.StartAsync();
        return container.GetConnectionString();
    });
}

/// <summary>A host with its own MySQL database, dropped on dispose.</summary>
public sealed class MySqlTestHost : ServerTestHost
{
    public MySqlTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "MySql";

    protected override TestServer Server => MySqlServer.Instance;

    public override IDataSourceProvider<ITestRecord, Key> Provider => Services.GetRequiredService<MySqlTestProvider>();

    public override IDataSourceBuilder Builder => Services.GetRequiredService<MySqlDataSourceBuilder<MySqlTestDb>>();

    public override IDataSourceBuilder FileStoreBuilder => Services.GetRequiredService<MySqlDataSourceBuilder<MySqlFileStore>>();

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => Services.GetRequiredService<MySqlTestProvider>().OpenDataSource();

    public override IQueryable<Customer> WithOrdersAndLines(IQueryable<Customer> customers)
        => base.WithOrdersAndLines(customers).AsSplitQuery();

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseMySqlDataSource<ITestRecord>(settings);
        services.UseMySqlDataSource<IExternalTestRecord>(ExternalSettings(settings));
    }

    public override IDataSourceProvider<IExternalTestRecord, Key> ExternalProvider => Services.GetRequiredService<MySqlExternalProvider>();

    public override IReadOnlyList<string> ExternalTables =>
    [
        "CREATE TABLE crm_customers (customer_id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, full_name VARCHAR(100) NOT NULL, email VARCHAR(200) NULL)",
        "CREATE TABLE crm_countries (code CHAR(2) NOT NULL PRIMARY KEY, name VARCHAR(100) NOT NULL)",
        "CREATE TABLE crm_tags (tag_id CHAR(36) NOT NULL PRIMARY KEY, label VARCHAR(100) NOT NULL)",
        "CREATE TABLE crm_order_lines (order_no INT NOT NULL, line_no INT NOT NULL, cust INT NOT NULL, qty INT NOT NULL, PRIMARY KEY (order_no, line_no), FOREIGN KEY (cust) REFERENCES crm_customers (customer_id))",
        "CREATE VIEW crm_customer_names AS SELECT customer_id, full_name FROM crm_customers"
    ];

    public override void Execute(string sql)
    {
        using var connection = new MySqlConnection(Settings.ConnectionString);
        connection.Open();
        using var command = new MySqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    protected override string WithDatabase(string serverConnectionString, string database)
        => new MySqlConnectionStringBuilder(serverConnectionString) { Database = database }.ConnectionString;

    protected override string DatabaseNameOf(string connectionString)
        => new MySqlConnectionStringBuilder(connectionString).Database;

    protected override bool DatabaseExists(string database)
    {
        using var connection = OpenServer();
        using var command = new MySqlCommand("SELECT 1 FROM information_schema.schemata WHERE schema_name = @name", connection);
        command.Parameters.AddWithValue("@name", database);
        return command.ExecuteScalar() != null;
    }

    protected override void DropDatabase(string database)
    {
        // Only this database's pool: ClearAllPools would close other tests' connections.
        using (var own = new MySqlConnection(WithDatabase(Server.ConnectionString, database)))
            MySqlConnection.ClearPool(own);
        using var connection = OpenServer();
        // Identifiers can't be parameters; the name is generated by the host and quoted.
        using var command = new MySqlCommand($"DROP DATABASE IF EXISTS `{database}`", connection);
        command.ExecuteNonQuery();
    }

    private MySqlConnection OpenServer()
    {
        var connection = new MySqlConnection(WithDatabase(Settings.ConnectionString, string.Empty));
        connection.Open();
        return connection;
    }
}
