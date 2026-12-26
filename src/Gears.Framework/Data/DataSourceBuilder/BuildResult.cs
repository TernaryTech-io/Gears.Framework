namespace Gears.Data;

/// <summary>
/// How a builder operation ended. Each value is the HTTP status code that describes it, so
/// <see cref="BuildResult.StatusCode"/> can be returned as is by an API.
/// </summary>
public enum BuildResultStatus
{
    /// <summary>The operation changed the store as asked (200 OK).</summary>
    Succeeded = 200,

    /// <summary>
    /// The store already matched, so nothing was changed (208 Already Reported). Counts as success.
    /// Not 304 Not Modified, because a 304 response can't carry the message.
    /// </summary>
    NoChanges = 208,

    /// <summary>
    /// The settings forbid the operation (403 Forbidden): an existing database, deletion turned off,
    /// or a read-only store.
    /// </summary>
    Refused = 403,

    /// <summary>The operation was attempted and failed (500 Internal Server Error); see <see cref="BuildResult.Exception"/>.</summary>
    Failed = 500,

    /// <summary>The provider can't do this operation (501 Not Implemented).</summary>
    NotSupported = 501
}

/// <summary>
/// The outcome of an <see cref="IDataSourceBuilder"/> operation: its status, a message saying what
/// happened (or why not), and the exception behind a failure.
/// </summary>
/// <param name="status">How the operation ended.</param>
/// <param name="message">What happened, written for the person running the operation.</param>
/// <param name="exception">The exception behind a failure, if there was one.</param>
public sealed class BuildResult(BuildResultStatus status, string message, Exception? exception = null)
{
    /// <summary>How the operation ended.</summary>
    public BuildResultStatus Status { get; } = status;

    /// <summary>What happened, or why nothing did.</summary>
    public string Message { get; } = message;

    /// <summary>The exception behind a failure, if there was one.</summary>
    public Exception? Exception { get; } = exception;

    /// <summary>Whether the store is now as asked: <see cref="BuildResultStatus.Succeeded"/> or <see cref="BuildResultStatus.NoChanges"/>.</summary>
    public bool IsSuccess => Status is BuildResultStatus.Succeeded or BuildResultStatus.NoChanges;

    /// <summary>The HTTP status code for <see cref="Status"/>.</summary>
    public int StatusCode => (int)Status;

    /// <summary>The operation changed the store.</summary>
    public static BuildResult Success(string message) => new(BuildResultStatus.Succeeded, message);

    /// <summary>The store already matched; nothing was changed.</summary>
    public static BuildResult NoChanges(string message) => new(BuildResultStatus.NoChanges, message);

    /// <summary>The settings forbid the operation.</summary>
    public static BuildResult Refused(string message) => new(BuildResultStatus.Refused, message);

    /// <summary>The operation failed.</summary>
    public static BuildResult Failed(string message, Exception? exception = null) => new(BuildResultStatus.Failed, message, exception);

    /// <summary>The provider can't do this operation.</summary>
    public static BuildResult NotSupported(string message) => new(BuildResultStatus.NotSupported, message);

    /// <inheritdoc/>
    public override string ToString() => $"{Status}: {Message}";
}
