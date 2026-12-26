using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>What <see cref="CodeWriter.WriteTo"/> does besides writing generated files.</summary>
public sealed class CodeWriterOptions
{
    /// <summary>Write the <c>.csproj</c>. Turn off when the destination already has its own project (e.g. a <c>dotnet new</c> template).</summary>
    public bool WriteProject { get; set; } = true;

    /// <summary>
    /// Delete files Gears.Framework generated earlier that this generation no longer produces (a
    /// class removed from the spec, a renamed project). Only files with the
    /// <see cref="GeneratedFile.Marker"/> are deleted.
    /// </summary>
    public bool DeleteStaleFiles { get; set; } = true;

    /// <summary>Write partial-class scaffolds that don't exist yet. Existing ones are never touched.</summary>
    public bool ScaffoldPartials { get; set; }

    /// <summary>
    /// Where scaffolds go, relative to the output directory (or absolute). Defaults to the output
    /// directory. A template that keeps generated files in <c>Models/Generated</c> and the
    /// developer's partials in <c>Models</c> writes to <c>Models/Generated</c> with <c>".."</c> here.
    /// </summary>
    public string? ScaffoldDirectory { get; set; }

    /// <summary>Logs what was written: a Debug summary, each file at Trace.</summary>
    public ILogger? Logger { get; set; }
}

/// <summary>The files <see cref="CodeWriter.WriteTo"/> touched, as paths relative to <see cref="Directory"/>.</summary>
public sealed class CodeWriteResult
{
    /// <summary>The output directory, absolute.</summary>
    public required string Directory { get; init; }

    /// <summary>Generated files created or changed.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Generated files whose content was already up to date, left untouched so incremental builds stay fast.</summary>
    public List<string> Unchanged { get; } = [];

    /// <summary>Stale generated files deleted.</summary>
    public List<string> Deleted { get; } = [];

    /// <summary>Scaffolds created, relative to <see cref="Directory"/> (<c>../Order.cs</c> with a <see cref="CodeWriterOptions.ScaffoldDirectory"/> of <c>..</c>).</summary>
    public List<string> Scaffolded { get; } = [];

    /// <summary>Generated files not written because a file Gears.Framework didn't generate is in the way.</summary>
    public List<string> Skipped { get; } = [];
}

/// <summary>
/// Writes <see cref="GeneratedCode"/> to a directory without ever touching developers' files:
/// a file is overwritten or deleted only if it carries the <see cref="GeneratedFile.Marker"/>,
/// and scaffolds are only created, never updated. Unchanged files aren't rewritten.
/// </summary>
public static class CodeWriter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Writes <paramref name="code"/> under <paramref name="directory"/>, creating it if needed.
    /// A file that can't be written or deleted is a <see cref="CodeDiagnosticIds.WriteFailed"/>
    /// error, and the other files are still written.
    /// </summary>
    public static CodeResult<CodeWriteResult> WriteTo(string directory, GeneratedCode code, CodeWriterOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(code);
        options ??= new CodeWriterOptions();
        var logger = options.Logger.OrNull();
        var start = Stopwatch.GetTimestamp();

        var root = Path.GetFullPath(directory);
        var result = new CodeWriteResult { Directory = root };
        List<CodeDiagnostic> diagnostics = [];

        if (Try(() => Directory.CreateDirectory(root), root, null, diagnostics))
        {
            foreach (var file in code.Files)
                Try(() => WriteFile(root, file, options, result, diagnostics), file.Path, file.SpecPath, diagnostics);
            if (options.DeleteStaleFiles)
                Try(() => DeleteStale(root, code, result, diagnostics), root, null, diagnostics);
        }

        var outcome = new CodeResult<CodeWriteResult>(result, diagnostics);
        logger.LogDiagnostics(diagnostics);
        if (logger.IsEnabled(LogLevel.Trace))
        {
            foreach (var path in result.Written) logger.LogTrace("Wrote {Path}.", path);
            foreach (var path in result.Scaffolded) logger.LogTrace("Scaffolded {Path}.", path);
            foreach (var path in result.Deleted) logger.LogTrace("Deleted stale {Path}.", path);
            foreach (var path in result.Skipped) logger.LogTrace("Skipped {Path}, which isn't generated.", path);
        }
        logger.LogStage(CodeDiagnosticStage.Write, code.Assembly.Name, outcome, start,
            $"{result.Written.Count} written, {result.Unchanged.Count} unchanged, {result.Deleted.Count} deleted, {result.Scaffolded.Count} scaffolded to {root}");
        return outcome;
    }

    private static void WriteFile(string root, GeneratedFile file, CodeWriterOptions options, CodeWriteResult result, List<CodeDiagnostic> diagnostics)
    {
        if (file.Kind == GeneratedFileKind.Project && !options.WriteProject)
            return;
        if (file.Kind == GeneratedFileKind.Scaffold && !options.ScaffoldPartials)
            return;

        var directory = file.Kind == GeneratedFileKind.Scaffold && options.ScaffoldDirectory is { } scaffolds
            ? Path.GetFullPath(Path.Combine(root, scaffolds))
            : root;
        var target = Path.GetFullPath(Path.Combine(directory, file.Path));
        if (!IsInside(directory, target))
        {
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.PathOutsideOutput, CodeDiagnosticSeverity.Error,
                $"'{file.Path}' would be written outside {directory}.", file.SpecPath));
            return;
        }

        if (file.Kind == GeneratedFileKind.Scaffold)
        {
            if (!File.Exists(target))
            {
                Write(target, file.Content);
                result.Scaffolded.Add(Path.GetRelativePath(root, target).Replace('\\', '/'));
            }
            return;
        }

        if (File.Exists(target))
        {
            var existing = File.ReadAllText(target);
            if (!GeneratedFile.IsGenerated(existing))
            {
                result.Skipped.Add(file.Path);
                diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.FileNotOwned, CodeDiagnosticSeverity.Warning,
                    $"'{file.Path}' exists and wasn't generated by Gears.Framework, so it was left unchanged.", file.SpecPath));
                return;
            }
            if (existing == file.Content)
            {
                result.Unchanged.Add(file.Path);
                return;
            }
        }

        Write(target, file.Content);
        result.Written.Add(file.Path);
    }

    private static void DeleteStale(string root, GeneratedCode code, CodeWriteResult result, List<CodeDiagnostic> diagnostics)
    {
        var current = new HashSet<string>(code.Files.Select(f => Path.GetFullPath(Path.Combine(root, f.Path))), StringComparer.OrdinalIgnoreCase);
        var candidates = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories));

        foreach (var path in candidates)
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (current.Contains(path) || IsBuildOutput(relative))
                continue;
            Try(() =>
            {
                if (!GeneratedFile.IsGenerated(File.ReadAllText(path)))
                    return;
                File.Delete(path);
                result.Deleted.Add(relative);
            }, relative, null, diagnostics);
        }
    }

    /// <summary>Runs <paramref name="action"/>, turning an IO failure into a <see cref="CodeDiagnosticIds.WriteFailed"/> error.</summary>
    private static bool Try(Action action, string path, string? specPath, List<CodeDiagnostic> diagnostics)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.WriteFailed, CodeDiagnosticSeverity.Error,
                $"'{path}' couldn't be written: {e.Message}", specPath) { FilePath = path });
            return false;
        }
    }

    private static bool IsBuildOutput(string relativePath)
        => relativePath.Split('/').Any(segment => segment.Equals("bin", StringComparison.OrdinalIgnoreCase) || segment.Equals("obj", StringComparison.OrdinalIgnoreCase));

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Utf8);
    }
}
