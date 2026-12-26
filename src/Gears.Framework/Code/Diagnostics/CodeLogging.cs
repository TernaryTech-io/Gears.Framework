using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gears.Code;

/// <summary>
/// How the pipeline logs. Each stage logs one Debug summary; detail (files, references) is
/// Trace. Diagnostics are logged at Debug, because the caller gets them in the
/// <see cref="CodeResult"/> and decides how to show them, except
/// <see cref="CodeDiagnosticIds.GenerationFailed"/>, a Gears.Framework bug, which is an Error.
/// </summary>
internal static class CodeLogging
{
    internal static ILogger OrNull(this ILogger? logger) => logger ?? NullLogger.Instance;

    internal static void LogDiagnostics(this ILogger logger, IEnumerable<CodeDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            var level = diagnostic.Id == CodeDiagnosticIds.GenerationFailed ? LogLevel.Error : LogLevel.Debug;
            if (logger.IsEnabled(level))
                logger.Log(level, "{Stage} {Id} {Severity}{SpecPath}: {Message}",
                    diagnostic.Stage, diagnostic.Id, diagnostic.Severity,
                    diagnostic.SpecPath is null ? string.Empty : $" at {diagnostic.SpecPath}", diagnostic.Message);
        }
    }

    internal static void LogStage(this ILogger logger, CodeDiagnosticStage stage, string assembly, CodeResult result, long startTimestamp, string detail)
    {
        logger.LogDebug("{Stage} {Assembly}: {Outcome}, {Detail}, {Errors} error(s), {Warnings} warning(s) in {ElapsedMs:F1} ms.",
            stage, assembly, result.Success ? "succeeded" : "failed", detail,
            result.Errors.Count(), result.Warnings.Count(), Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
    }
}
