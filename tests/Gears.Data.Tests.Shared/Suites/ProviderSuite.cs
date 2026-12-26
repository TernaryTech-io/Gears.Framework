using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// Base for the shared suites. xUnit creates a new instance per test, so each test gets its own
/// host (and store) and every host it creates is disposed when the test finishes.
/// </summary>
public abstract class ProviderSuite : IDisposable
{
    private readonly List<ProviderTestHost> _hosts = [];
    private ProviderTestHost? _host;

    /// <summary>A host with default settings whose database has been created.</summary>
    protected ProviderTestHost Host => _host ??= NewHost();

    /// <summary>The lowest level the suite's hosts log at.</summary>
    protected virtual LogLevel MinimumLogLevel => LogLevel.Trace;

    /// <summary>Creates a provider host; the derived (provider) test class supplies it.</summary>
    protected abstract ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel);

    /// <summary>Creates another host, optionally creating its database.</summary>
    /// <param name="configure">Adjusts the default settings (e.g. point at <see cref="Host"/>'s store).</param>
    /// <param name="createDatabase">Create fresh tables before returning.</param>
    protected ProviderTestHost NewHost(Action<DatabaseSettings>? configure = null, bool createDatabase = true)
    {
        var host = CreateHost(configure, MinimumLogLevel);
        _hosts.Add(host);
        if (createDatabase)
            host.CreateDatabase();
        return host;
    }

    /// <summary>The current test's cancellation token.</summary>
    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var host in _hosts)
            host.Dispose();
        GC.SuppressFinalize(this);
    }
}
