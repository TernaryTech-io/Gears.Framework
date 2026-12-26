using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// A host for a server-based provider: each host gets its own uniquely named database on the
/// provider's <see cref="TestServer"/>, dropped when the host is disposed. Tests skip when the
/// server isn't available.
/// </summary>
public abstract class ServerTestHost : ProviderTestHost
{
    // Initialized before the base constructor runs, so CreateSettings can use it.
    private readonly string _databaseName = $"ternary_{Guid.NewGuid():N}";

    /// <inheritdoc/>
    protected ServerTestHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel)
        : base(configure, minimumLevel)
    {
    }

    /// <summary>The server the host's database is created on.</summary>
    protected abstract TestServer Server { get; }

    /// <summary>The name of the database the host's settings point at.</summary>
    public string DatabaseName => DatabaseNameOf(Settings.ConnectionString);

    /// <inheritdoc/>
    public override bool StoreExists => DatabaseExists(DatabaseName);

    /// <summary><paramref name="serverConnectionString"/> pointed at <paramref name="database"/>.</summary>
    protected abstract string WithDatabase(string serverConnectionString, string database);

    /// <summary>The database a connection string points at.</summary>
    protected abstract string DatabaseNameOf(string connectionString);

    /// <summary>Whether <paramref name="database"/> exists on the server.</summary>
    protected abstract bool DatabaseExists(string database);

    /// <summary>Drops <paramref name="database"/> if it exists, closing other connections to it.</summary>
    protected abstract void DropDatabase(string database);

    /// <inheritdoc/>
    protected override DatabaseSettings CreateSettings()
        => new DatabaseSettings()
            .UseConnection(WithDatabase(Server.ConnectionString, _databaseName))
            .UseNewDatabase();

    /// <inheritdoc/>
    public override void Dispose()
    {
        var database = DatabaseName;
        base.Dispose();
        try
        {
            DropDatabase(database);
        }
        catch (Exception)
        {
            // Best effort: a container is thrown away anyway, and a shared server keeps the name unique.
        }
    }
}
