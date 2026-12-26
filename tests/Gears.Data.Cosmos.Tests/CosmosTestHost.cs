using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;
using Testcontainers.CosmosDb;

namespace Gears.Data.Cosmos.Tests;

public sealed class CosmosTestDb : CosmosDataSource<CosmosTestDb, ITestRecord>
{
    public CosmosTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public sealed class CosmosTestProvider : CosmosDataSourceProvider<CosmosTestDb, ITestRecord>
{
    public CosmosTestProvider(ILogger<CosmosTestProvider> logger, CosmosDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

public interface ICosmosExternalRecord : IRecord
{
}

[DbTable("external_documents")]
public sealed class CosmosExternalDocument : ExternalRecord, ICosmosExternalRecord
{
    [Key(Generated = KeyGeneration.None)]
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}

public sealed class CosmosExternalDb : CosmosDataSource<CosmosExternalDb, ICosmosExternalRecord>
{
    public CosmosExternalDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public sealed class CosmosExternalProvider : CosmosDataSourceProvider<CosmosExternalDb, ICosmosExternalRecord>
{
    public CosmosExternalProvider(ILogger<CosmosExternalProvider> logger, CosmosDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

public interface ICosmosInvalidExternalRecord : IRecord
{
}

[DbTable("invalid_external")]
public sealed class InvalidExternalDocument : ExternalRecord, ICosmosInvalidExternalRecord
{
    [Key(Generated = KeyGeneration.None)]
    public int Number { get; set; }
}

public sealed class InvalidCosmosDb
    : CosmosDataSource<InvalidCosmosDb, ICosmosInvalidExternalRecord>
{
    public InvalidCosmosDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }

    public void ValidateExternalKey()
        => ConfigureExternalKey(new ModelBuilder().Entity(typeof(InvalidExternalDocument)), typeof(InvalidExternalDocument));
}

public static class CosmosServer
{
    private static CosmosDbContainer? _container;

    public static TestServer Instance { get; } = new("Cosmos DB", "TERNARY_COSMOS", async () =>
    {
        _container = new CosmosDbBuilder(
            "mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview").Build();
        await _container.StartAsync();
        return _container.GetConnectionString();
    });

    public static HttpClient? HttpClient => _container?.HttpClient;

    public static CosmosClientOptions ClientOptions()
    {
        var options = new CosmosClientOptions();
        if (_container is null)
            return options;
        options.ConnectionMode = ConnectionMode.Gateway;
        options.HttpClientFactory = () => _container.HttpClient;
        return options;
    }
}

public sealed class CosmosTestHost : ServerTestHost
{
    private string? _databaseName;

    public CosmosTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "Cosmos";


    public override bool DetectsConcurrencyConflicts => true;

    protected override TestServer Server => CosmosServer.Instance;

    public override IDataSourceProvider<ITestRecord, Key> Provider
        => Services.GetRequiredService<CosmosTestProvider>();

    public override IDataSourceBuilder Builder
        => Services.GetRequiredService<CosmosDataSourceBuilder<CosmosTestDb>>();

    public override IDataSourceBuilder? FileStoreBuilder => null;

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource()
        => Services.GetRequiredService<CosmosTestProvider>().OpenDataSource();

    internal CosmosTestDb OpenCosmos()
        => Services.GetRequiredService<CosmosTestProvider>().OpenDataSource();

    public override bool GeneratesSql => false;

    public override bool SupportsNavigations => false;

    public override bool EnforcesUniqueIndexes => false;

    public override bool LogsCommands => false;

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        settings.DatabaseName ??= _databaseName;
        services.UseCosmosDataSource<ITestRecord>(settings, ConfigureEmulator);
        services.UseCosmosDataSource<ICosmosExternalRecord>(
            ExternalSettings(settings),
            ConfigureEmulator);
    }

    protected override string WithDatabase(string serverConnectionString, string database)
    {
        _databaseName = database;
        return serverConnectionString;
    }

    protected override string DatabaseNameOf(string connectionString)
        => _databaseName ?? throw new InvalidOperationException("The Cosmos test database name was not initialized.");

    protected override bool DatabaseExists(string database)
    {
        using var client = Client();
        try
        {
            client.GetDatabase(database).ReadAsync().GetAwaiter().GetResult();
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    protected override void DropDatabase(string database)
    {
        using var client = Client();
        try
        {
            client.GetDatabase(database).DeleteAsync().GetAwaiter().GetResult();
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    internal IDataSourceProvider<ICosmosExternalRecord, Key> External
        => Services.GetRequiredService<CosmosExternalProvider>();

    internal CosmosClient Client()
        => new(Settings.ConnectionString, CosmosServer.ClientOptions());

    /// <summary>
    /// A settings switch for tests that prove a path is async end to end: EF's Cosmos provider
    /// then throws on any blocking call again, which the provider's defaults otherwise allow.
    /// </summary>
    public const string RefuseSyncIo = "Tests.RefuseSyncIo";

    private static void ConfigureEmulator(DatabaseSettings settings, DbContextOptionsBuilder options)
    {
        options.ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        if (settings.AdditionalProperties.ContainsKey(RefuseSyncIo))
            options.ConfigureWarnings(warnings => warnings.Throw(CosmosEventId.SyncNotSupported));
        if (CosmosServer.HttpClient is not { } httpClient)
            return;
        options.UseCosmos(
            settings.ConnectionString,
            settings.DatabaseName!,
            cosmos => cosmos
                .ConnectionMode(ConnectionMode.Gateway)
                .HttpClientFactory(() => httpClient));
    }
}
