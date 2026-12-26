using LiteDB;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.LiteDb.Tests;

/// <summary>The LiteDB data source for the shared test models.</summary>
public class LiteDbTestDb : LiteDbDataSource<LiteDbTestDb, ITestRecord>
{
    public LiteDbTestDb(LiteDbOptions options, DatabaseSettings settings, ILogger logger)
        : base(options, settings, logger)
    {
    }
}

/// <summary>The LiteDB provider for the shared test models.</summary>
public class LiteDbTestProvider : LiteDbDataProvider<LiteDbTestDb, ITestRecord>
{
    public LiteDbTestProvider(ILogger<LiteDbTestProvider> logger, LiteDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>The LiteDB data source for the external document models (collections it doesn't own).</summary>
public class LiteDbDocumentDb : LiteDbDataSource<LiteDbDocumentDb, IExternalDocumentRecord>
{
    public LiteDbDocumentDb(LiteDbOptions options, DatabaseSettings settings, ILogger logger)
        : base(options, settings, logger)
    {
    }
}

/// <summary>The LiteDB provider for the external document models.</summary>
public class LiteDbDocumentProvider : LiteDbDataProvider<LiteDbDocumentDb, IExternalDocumentRecord>
{
    public LiteDbDocumentProvider(ILogger<LiteDbDocumentProvider> logger, LiteDbDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>A LiteDB host backed by its own database file in a temp folder, deleted on dispose.</summary>
public sealed class LiteDbTestHost : ProviderTestHost
{
    /// <summary>The folder every test database file is created in.</summary>
    public static readonly string Folder = Path.Combine(Path.GetTempPath(), "gears-data-tests", "litedb");

    public LiteDbTestHost(Action<DatabaseSettings>? configure = null, LogLevel minimumLevel = LogLevel.Trace)
        : base(configure, minimumLevel)
    {
    }

    public override string ProviderName => "LiteDb";

    public override IDataSourceProvider<ITestRecord, Key> Provider => Services.GetRequiredService<LiteDbTestProvider>();

    public override IDataSourceBuilder Builder => Services.GetRequiredService<LiteDbDataSourceBuilder<LiteDbTestDb>>();

    public override IDataSourceBuilder FileStoreBuilder => Services.GetRequiredService<LiteDbDataSourceBuilder<LiteDbFileStore>>();

    /// <summary>The database file's full path.</summary>
    public string DatabasePath => new LiteDbConnectionString(Settings.ConnectionString).File.FullName;

    public override bool StoreExists => File.Exists(DatabasePath);

    public override IDatabaseSource<ITestRecord, Key> OpenDataSource() => Services.GetRequiredService<LiteDbTestProvider>().OpenDataSource();

    public override bool TracksChanges => false;

    public override bool LogsCommands => false;

    public override bool GeneratesSql => false;

    // LiteDB's own file storage, not the shared DataChunk engine.
    public override bool StoresFileChunks => false;

    // References are stored as DbRefs, but there is no Include, inverse maintenance or cascade delete.
    public override bool SupportsNavigations => false;

    protected override DatabaseSettings CreateSettings()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{Guid.NewGuid():N}.db");
        return new DatabaseSettings()
            .UseConnection($"Filename={path}")
            .UseNewDatabase();
    }

    protected override void Register(IServiceCollection services, DatabaseSettings settings)
    {
        services.UseLiteDbDataSource<ITestRecord>(settings);
        services.UseLiteDbDataSource<IExternalDocumentRecord>(ExternalSettings(settings));
    }

    public override IDataSourceProvider<IExternalDocumentRecord, Key> DocumentProvider => Services.GetRequiredService<LiteDbDocumentProvider>();

    public override void InsertDocument(string collection, string json)
    {
        using var db = Open();
        db.GetCollection(collection).Insert(JsonSerializer.Deserialize(json).AsDocument);
    }

    public override IReadOnlyDictionary<string, string> Document(string collection, string idJson)
    {
        using var db = Open();
        var document = db.GetCollection(collection).FindById(JsonSerializer.Deserialize(idJson))
            ?? throw new InvalidOperationException($"{collection} has no document {idJson}.");
        Dictionary<string, string> values = [];
        Flatten(document, "", values);
        return values;
    }

    private static void Flatten(BsonValue value, string path, Dictionary<string, string> values)
    {
        if (value.IsDocument)
            foreach (var element in value.AsDocument)
                Flatten(element.Value, path.Length == 0 ? element.Key : $"{path}.{element.Key}", values);
        else if (value.IsArray)
            for (var i = 0; i < value.AsArray.Count; i++)
                Flatten(value.AsArray[i], $"{path}.{i}", values);
        else
            values[path] = $"{value.Type}:{Convert.ToString(value.RawValue, System.Globalization.CultureInfo.InvariantCulture)}";
    }

    private LiteDatabase Open()
        => new(new ConnectionString(Settings.ConnectionString) { Connection = ConnectionType.Shared });

    public override void Dispose()
    {
        var path = DatabasePath;
        base.Dispose();
        foreach (var file in new[] { path, Path.ChangeExtension(path, "-log.db"), path.Replace(".db", "-log.db") })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Left for the OS temp cleanup.
            }
        }
    }
}
