using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Gears.Data.MongoDb.Tests;

/// <summary>The MongoDB data source for the shared test models.</summary>
public class MongoDbTestDb : MongoDbDataSource<MongoDbTestDb, ITestRecord>
{
    public MongoDbTestDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The MongoDB provider for the shared test models.</summary>
public class MongoDbTestProvider : MongoDbDataProvider<MongoDbTestDb, ITestRecord>
{
    public MongoDbTestProvider(ILogger<MongoDbTestProvider> logger, MongoDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The MongoDB data source for the external document models (collections it doesn't own).</summary>
public class MongoDbDocumentDb : MongoDbDataSource<MongoDbDocumentDb, IExternalDocumentRecord>
{
    public MongoDbDocumentDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

/// <summary>The MongoDB provider for the external document models.</summary>
public class MongoDbDocumentProvider : MongoDbDataProvider<MongoDbDocumentDb, IExternalDocumentRecord>
{
    public MongoDbDocumentProvider(ILogger<MongoDbDocumentProvider> logger, MongoDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// The MongoDB server the tests run against: <c>TERNARY_MONGODB</c> when set, otherwise a
/// single-node replica set in a container (EF's MongoDB provider saves in transactions, which
/// need a replica set).
/// </summary>
public static class MongoDbServer
{
    public static TestServer Instance { get; } = new("MongoDB", "TERNARY_MONGODB", async () =>
    {
        var container = new MongoDbBuilder("mongo:8.0").WithReplicaSet().Build();
        await container.StartAsync();
        return container.GetConnectionString();
    });
}

/// <summary>A host with its own MongoDB database, dropped on dispose.</summary>
public sealed class MongoDbTestHost : ServerTestHost
{
    public MongoDbTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "MongoDb";


    public override bool DetectsConcurrencyConflicts => true;

    protected override TestServer Server => MongoDbServer.Instance;

    public override IDataSourceProvider<ITestRecord, Key> Provider => Services.GetRequiredService<MongoDbTestProvider>();

    public override IDataSourceBuilder Builder => Services.GetRequiredService<MongoDbDataSourceBuilder<MongoDbTestDb>>();

    public override IDataSourceBuilder FileStoreBuilder => Services.GetRequiredService<MongoDbDataSourceBuilder<MongoDbFileStore>>();

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => Services.GetRequiredService<MongoDbTestProvider>().OpenDataSource();

    public override bool GeneratesSql => false;

    public override bool SupportsNavigations => false;

    // EF's MongoDB provider logs writes as updates rather than database commands.
    public override string CommandLogCategory => "Microsoft.EntityFrameworkCore.Update";

    // Each host has its own logger factory, so EF builds an internal service provider per host
    // and warns (as an error, for this provider) once a run passes twenty. An app has one.
    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseMongoDbDataSource<ITestRecord>(settings,
            (_, options) => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)));
        services.UseMongoDbDataSource<IExternalDocumentRecord>(ExternalSettings(settings),
            (_, options) => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)));
    }

    // EF's MongoDB provider writes a changed embedded document whole.
    public override bool KeepsUnmappedEmbeddedFields => false;

    public override IDataSourceProvider<IExternalDocumentRecord, Key> DocumentProvider => Services.GetRequiredService<MongoDbDocumentProvider>();

    public override void InsertDocument(string collection, string json)
        => Database().GetCollection<BsonDocument>(collection).InsertOne(BsonDocument.Parse(json));

    public override IReadOnlyDictionary<string, string> Document(string collection, string idJson)
    {
        var document = Database().GetCollection<BsonDocument>(collection)
            .Find(BsonDocument.Parse($"{{\"_id\": {idJson}}}")).FirstOrDefault()
            ?? throw new InvalidOperationException($"{collection} has no document {idJson}.");
        Dictionary<string, string> values = [];
        Flatten(document, "", values);
        return values;
    }

    private static void Flatten(BsonValue value, string path, Dictionary<string, string> values)
    {
        if (value is BsonDocument document)
            foreach (var element in document)
                Flatten(element.Value, path.Length == 0 ? element.Name : $"{path}.{element.Name}", values);
        else if (value is BsonArray array)
            for (var i = 0; i < array.Count; i++)
                Flatten(array[i], $"{path}.{i}", values);
        else
            values[path] = $"{value.BsonType}:{(value.IsBsonNull ? "" : Convert.ToString(BsonTypeMapper.MapToDotNetValue(value), System.Globalization.CultureInfo.InvariantCulture))}";
    }

    private IMongoDatabase Database()
        => Client().GetDatabase(MongoUrl.Create(Settings.ConnectionString).DatabaseName);

    protected override string WithDatabase(string serverConnectionString, string database)
    {
        var url = new MongoUrlBuilder(serverConnectionString) { DatabaseName = database };
        // With a database in the URL, credentials would otherwise authenticate against it.
        if (url.Username != null && url.AuthenticationSource == null)
            url.AuthenticationSource = "admin";
        // ToString() redacts the credentials (MongoDB.Driver 3.14+), which then fail to authenticate.
        return url.ToMongoUrl().Url;
    }

    protected override string DatabaseNameOf(string connectionString)
        => MongoUrl.Create(connectionString).DatabaseName;

    protected override bool DatabaseExists(string database)
        => Client().ListDatabaseNames().ToList().Contains(database);

    protected override void DropDatabase(string database)
        => Client().DropDatabase(database);

    private MongoClient Client()
        => new(Settings.ConnectionString);
}
