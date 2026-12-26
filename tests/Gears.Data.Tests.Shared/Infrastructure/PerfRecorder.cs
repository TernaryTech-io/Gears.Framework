using System.Diagnostics;
using System.Globalization;

namespace Gears.Data.Tests;

/// <summary>
/// Times operations, writes the result to the test output, and appends a row to a CSV file so
/// runs can be compared over time. The file is <c>perf-results.csv</c> in the test output folder,
/// or the path in the <c>TERNARY_PERF_RESULTS</c> environment variable.
/// </summary>
public static class PerfRecorder
{
    private static readonly object FileLock = new();
    private const string Header = "timestamp,framework,provider,test,size_bytes,chunk_size,count,elapsed_ms,mb_per_sec,ops_per_sec";

    /// <summary>Where results are appended.</summary>
    public static string ResultsPath
        => Environment.GetEnvironmentVariable("TERNARY_PERF_RESULTS") is { Length: > 0 } path
            ? path
            : Path.Combine(AppContext.BaseDirectory, "perf-results.csv");

    /// <summary>Runs <paramref name="action"/> and records how long it took.</summary>
    /// <returns>The elapsed time.</returns>
    public static TimeSpan Measure(string provider, string test, Action action, long sizeBytes = 0, int chunkSize = 0, int count = 0)
    {
        var sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        Record(provider, test, sw.Elapsed, sizeBytes, chunkSize, count);
        return sw.Elapsed;
    }

    /// <inheritdoc cref="Measure"/>
    public static async Task<TimeSpan> MeasureAsync(string provider, string test, Func<Task> action, long sizeBytes = 0, int chunkSize = 0, int count = 0)
    {
        var sw = Stopwatch.StartNew();
        await action();
        sw.Stop();
        Record(provider, test, sw.Elapsed, sizeBytes, chunkSize, count);
        return sw.Elapsed;
    }

    /// <summary>Writes a measurement to the test output and the CSV file.</summary>
    public static void Record(string provider, string test, TimeSpan elapsed, long sizeBytes = 0, int chunkSize = 0, int count = 0)
    {
        var ms = elapsed.TotalMilliseconds;
        double mbps = sizeBytes > 0 && ms > 0 ? sizeBytes / 1_048_576d / elapsed.TotalSeconds : 0;
        double ops = count > 0 && ms > 0 ? count / elapsed.TotalSeconds : 0;
        var framework = AppContext.TargetFrameworkName?.Replace(".NETCoreApp,Version=", "") ?? "unknown";

        var summary = $"PERF {provider} {test}: {ms:F1} ms"
            + (sizeBytes > 0 ? $", {sizeBytes:N0} bytes, {mbps:F2} MB/s" : "")
            + (chunkSize > 0 ? $", chunk {chunkSize:N0}" : "")
            + (count > 0 ? $", {count:N0} ops, {ops:F0} ops/s" : "");
        TestContext.Current.TestOutputHelper?.WriteLine(summary);

        var row = string.Join(',',
            DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            framework,
            provider,
            Csv(test),
            sizeBytes.ToString(CultureInfo.InvariantCulture),
            chunkSize.ToString(CultureInfo.InvariantCulture),
            count.ToString(CultureInfo.InvariantCulture),
            ms.ToString("F2", CultureInfo.InvariantCulture),
            mbps.ToString("F3", CultureInfo.InvariantCulture),
            ops.ToString("F1", CultureInfo.InvariantCulture));
        lock (FileLock)
        {
            var path = ResultsPath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            if (!File.Exists(path))
                File.WriteAllText(path, Header + Environment.NewLine);
            File.AppendAllText(path, row + Environment.NewLine);
        }
    }

    private static string Csv(string value)
        => value.Contains(',') || value.Contains('"') ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
