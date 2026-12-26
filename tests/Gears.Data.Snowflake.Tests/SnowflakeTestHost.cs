using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Snowflake.Data.Client;

namespace Gears.Data.Snowflake.Tests;

/// <summary>The Snowflake data source for the shared test models.</summary>
public class SnowflakeTestDb : SnowflakeDataSource<SnowflakeTestDb, ITestRecord>
{
    public SnowflakeTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }

    /// <summary>Runs the pre-save stamping without saving, so tests need no account.</summary>
    public void StampTimestamps() => UpdateTimestamps();
}

/// <summary>The Snowflake provider for the shared test models.</summary>
public class SnowflakeTestProvider : SnowflakeDataSourceProvider<SnowflakeTestDb, ITestRecord>
{
    public SnowflakeTestProvider(ILogger<SnowflakeTestProvider> logger, SnowflakeDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The Snowflake data source for the external test models.</summary>
public class SnowflakeExternalDb : SnowflakeDataSource<SnowflakeExternalDb, IExternalTestRecord>
{
    public SnowflakeExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The Snowflake provider for the external test models.</summary>
public class SnowflakeExternalProvider
    : SnowflakeDataSourceProvider<SnowflakeExternalDb, IExternalTestRecord>
{
    public SnowflakeExternalProvider(
        ILogger<SnowflakeExternalProvider> logger,
        SnowflakeDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The account the Snowflake tests run against, configured only through a secret.</summary>
public static class SnowflakeServer
{
    public static TestServer Instance { get; } = new("Snowflake", "TERNARY_SNOWFLAKE", null);
}

/// <summary>A host with a unique Snowflake database, dropped on dispose.</summary>
public sealed class SnowflakeTestHost : ServerTestHost
{
    public SnowflakeTestHost(
        Action<DatabaseSettings>? configure = null,
        LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "Snowflake";


    public override bool DetectsConcurrencyConflicts => true;

    public override bool EnforcesUniqueIndexes => false;

    protected override TestServer Server => SnowflakeServer.Instance;

    public override IDataSourceProvider<ITestRecord, Key> Provider
        => Services.GetRequiredService<SnowflakeTestProvider>();

    public override IDataSourceBuilder Builder
        => Services.GetRequiredService<SnowflakeDataSourceBuilder<SnowflakeTestDb>>();

    public override IDataSourceBuilder? FileStoreBuilder => null;

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource()
        => Services.GetRequiredService<SnowflakeTestProvider>().OpenDataSource();

    public override IDataSourceProvider<IExternalTestRecord, Key> ExternalProvider
        => Services.GetRequiredService<SnowflakeExternalProvider>();

    public override string ExternalTable(string table) => $"\"crm\".\"{table.Replace("\"", "\"\"")}\"";

    public override string ExternalColumn(string column) => $"\"{column.Replace("\"", "\"\"")}\"";

    public override IReadOnlyList<string> ExternalTables =>
    [
        "CREATE SCHEMA \"crm\"",
        "CREATE TABLE \"crm\".\"crm_customers\" (\"customer_id\" NUMBER(38,0) AUTOINCREMENT NOT NULL PRIMARY KEY, \"full_name\" VARCHAR(100) NOT NULL, \"email\" VARCHAR(200) NULL)",
        "CREATE TABLE \"crm\".\"crm_countries\" (\"code\" CHAR(2) NOT NULL PRIMARY KEY, \"name\" VARCHAR(100) NOT NULL)",
        "CREATE TABLE \"crm\".\"crm_tags\" (\"tag_id\" VARCHAR(36) NOT NULL PRIMARY KEY, \"label\" VARCHAR(100) NOT NULL)",
        "CREATE TABLE \"crm\".\"crm_order_lines\" (\"order_no\" NUMBER(38,0) NOT NULL, \"line_no\" NUMBER(38,0) NOT NULL, \"cust\" NUMBER(38,0) NOT NULL, \"qty\" NUMBER(38,0) NOT NULL, PRIMARY KEY (\"order_no\", \"line_no\"))",
        "CREATE VIEW \"crm\".\"crm_customer_names\" AS SELECT \"customer_id\", \"full_name\" FROM \"crm\".\"crm_customers\""
    ];

    public override void Execute(string sql)
    {
        using var connection = OpenConnection(Settings.ConnectionString);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseSnowflakeDataSource<ITestRecord>(settings);
        services.UseSnowflakeDataSource<IExternalTestRecord>(ExternalSettings(settings));
    }

    protected override string WithDatabase(string serverConnectionString, string database)
    {
        var builder = new SnowflakeDbConnectionStringBuilder { ConnectionString = serverConnectionString };
        builder["db"] = database.ToUpperInvariant();
        return builder.ConnectionString;
    }

    protected override string DatabaseNameOf(string connectionString)
    {
        var builder = new SnowflakeDbConnectionStringBuilder { ConnectionString = connectionString };
        return Convert.ToString(builder["db"])?.ToUpperInvariant()
            ?? throw new InvalidOperationException("The Snowflake test connection string must specify db.");
    }

    protected override bool DatabaseExists(string database)
    {
        using var connection = OpenConnection(Server.ConnectionString);
        using var command = connection.CreateCommand();
        command.CommandText = $"SHOW DATABASES LIKE '{database.Replace("'", "''")}'";
        using var reader = command.ExecuteReader();
        return reader.Read();
    }

    protected override void DropDatabase(string database)
    {
        using var connection = OpenConnection(Server.ConnectionString);
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS \"{database.Replace("\"", "\"\"")}\"";
        command.ExecuteNonQuery();
    }

    private static SnowflakeDbConnection OpenConnection(string connectionString)
    {
        var connection = new SnowflakeDbConnection(connectionString);
        connection.Open();
        return connection;
    }
}
