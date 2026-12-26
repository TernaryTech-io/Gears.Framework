using Microsoft.Extensions.Logging;
using System.Text.Json.Serialization;

namespace Gears.Data.Api;

/// <summary>The outcome of a builder operation run through <see cref="Controllers.BuilderController"/>.</summary>
/// <param name="Operation">The builder method that ran, e.g. <c>CreateTables</c>.</param>
/// <param name="Succeeded">Whether the store is now as asked (<see cref="BuildResult.IsSuccess"/>).</param>
/// <param name="Status">How the operation ended (<see cref="BuildResult.Status"/>); the response's status code is its number.</param>
/// <param name="Message">What happened, or why not (<see cref="BuildResult.Message"/>).</param>
/// <param name="Error">The message of the exception behind a failure, if there was one.</param>
/// <param name="Log">What the builder logged while it ran, at <see cref="LogLevel.Debug"/> and above.</param>
public sealed record BuilderResult(string Operation, bool Succeeded, [property: JsonConverter(typeof(JsonStringEnumConverter))] BuildResultStatus Status, string Message, string? Error, IReadOnlyList<BuilderLogEntry> Log);

/// <summary>One message a builder logged.</summary>
/// <param name="Level">The log level.</param>
/// <param name="Message">The formatted message.</param>
/// <param name="Error">The logged exception's message, if any.</param>
public sealed record BuilderLogEntry(string Level, string Message, string? Error);

/// <summary>
/// What the builder for one record interface and store is and how it is configured, as returned by
/// <see cref="Controllers.BuilderController.Info"/>. The connection string is left out.
/// </summary>
/// <param name="Interface">The record interface.</param>
/// <param name="Provider">The data source provider.</param>
/// <param name="DataSource">The data source type the builder builds the store for.</param>
/// <param name="Builder">The builder type.</param>
/// <param name="Mode">The settings' <see cref="DatabaseSettings.Mode"/>.</param>
/// <param name="DatabaseName">The settings' <see cref="DatabaseSettings.DatabaseName"/>.</param>
/// <param name="Schema">The settings' <see cref="DatabaseSettings.Schema"/>.</param>
/// <param name="AllowsDestructiveChanges">Whether the builder may drop the database (<see cref="DatabaseSettings.AllowsDestructiveChanges"/>).</param>
/// <param name="ProtectedSchemas">Schemas the builder never drops.</param>
/// <param name="SupportsMigrations">Whether the builder manages migrations (<see cref="IEntityFrameworkDataSourceBuilder"/>).</param>
/// <param name="MigrationsEnabled">Whether create/update calls are routed through migrations.</param>
/// <param name="HasFileStore">Whether the provider has a file store, with its own builder under <c>builder/files</c>.</param>
/// <param name="RecordTypes">The record types the data source serves.</param>
public sealed record BuilderInfo(
    string Interface,
    string Provider,
    string DataSource,
    string Builder,
    string Mode,
    string? DatabaseName,
    string? Schema,
    bool AllowsDestructiveChanges,
    IReadOnlyList<string> ProtectedSchemas,
    bool SupportsMigrations,
    bool MigrationsEnabled,
    bool HasFileStore,
    IReadOnlyList<string> RecordTypes);

/// <summary>
/// Collects what a builder logs during one request, at <see cref="LogLevel.Debug"/> and above, so
/// it can be returned with the result.
/// </summary>
internal sealed class BuilderLog
{
    private readonly List<BuilderLogEntry> _entries = [];

    public IReadOnlyList<BuilderLogEntry> Entries
    {
        get { lock (_entries) return [.. _entries]; }
    }

    public void Add(LogLevel level, string message, Exception? exception)
    {
        lock (_entries)
            _entries.Add(new(level.ToString(), message, exception?.Message));
    }
}

/// <summary>
/// An <see cref="ILogger{TCategoryName}"/> for a builder that records into a <see cref="BuilderLog"/>
/// and forwards to the application's logger.
/// </summary>
/// <typeparam name="T">The builder type, so the builder's constructor accepts it.</typeparam>
/// <param name="inner">The application's logger for the builder.</param>
/// <param name="log">The request's log.</param>
internal sealed class BuilderLogger<T>(ILogger inner, BuilderLog log) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        => inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel)
        => logLevel >= LogLevel.Debug && logLevel != LogLevel.None || inner.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Debug && logLevel != LogLevel.None)
            log.Add(logLevel, formatter(state, exception), exception);
        if (inner.IsEnabled(logLevel))
            inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
