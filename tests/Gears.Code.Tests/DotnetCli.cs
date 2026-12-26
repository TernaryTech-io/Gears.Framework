using System.Diagnostics;

namespace Gears.Code.Tests;

/// <summary>Runs the real <c>dotnet</c> CLI, for integration tests.</summary>
internal static class DotnetCli
{
    /// <summary>Runs <c>dotnet build</c> on a folder or project and asserts it succeeds.</summary>
    internal static async Task AssertBuildsAsync(string target, CancellationToken cancellation)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var start = new ProcessStartInfo(dotnet, ["build", "-nologo", "-v", "q", target])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Directory.Exists(target) ? target : Path.GetDirectoryName(target)!
        };
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var error = process.StandardError.ReadToEndAsync(cancellation);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        await process.WaitForExitAsync(timeout.Token);

        Assert.True(process.ExitCode == 0, await output + await error);
    }
}
