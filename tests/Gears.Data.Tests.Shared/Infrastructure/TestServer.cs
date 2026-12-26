namespace Gears.Data.Tests;

/// <summary>
/// A database server shared by every test in a run: the server named by an environment variable
/// when it's set, otherwise a throwaway container started on first use (Testcontainers removes it
/// when the test process exits). When neither is available, tests using it are skipped.
/// </summary>
/// <remarks>
/// The container start is a delegate so the shared sources don't depend on Testcontainers; each
/// server provider's test project supplies it.
/// </remarks>
public sealed class TestServer
{
    private readonly Lazy<Task<(string? ConnectionString, string Reason)>> _resolved;

    /// <summary>Initializes a new instance of the <see cref="TestServer"/> class.</summary>
    /// <param name="name">The server's name, for skip messages (e.g. <c>PostgreSQL</c>).</param>
    /// <param name="environmentVariable">Names an existing server's connection string, used instead of a container.</param>
    /// <param name="startContainer">Starts a container and returns its connection string; <see langword="null"/> for none.</param>
    public TestServer(string name, string environmentVariable, Func<Task<string>>? startContainer)
    {
        Name = name;
        EnvironmentVariable = environmentVariable;
        _resolved = new(async () =>
        {
            var configured = Environment.GetEnvironmentVariable(environmentVariable);
            if (!string.IsNullOrWhiteSpace(configured))
                return (configured, string.Empty);
            if (startContainer == null)
                return (null, $"No {name} server: set {environmentVariable}.");
            try
            {
                return (await startContainer(), string.Empty);
            }
            catch (Exception ex)
            {
                return (null, $"No {name} server: set {environmentVariable}, or start Docker for a test container ({ex.GetType().Name}: {ex.Message}).");
            }
        });
    }

    /// <summary>The server's name.</summary>
    public string Name { get; }

    /// <summary>The environment variable naming an existing server.</summary>
    public string EnvironmentVariable { get; }

    /// <summary>The server's connection string. Skips the current test when no server is available.</summary>
    public string ConnectionString
    {
        get
        {
            var (connectionString, reason) = _resolved.Value.GetAwaiter().GetResult();
            if (connectionString == null)
                Assert.Skip(reason);
            return connectionString;
        }
    }
}
