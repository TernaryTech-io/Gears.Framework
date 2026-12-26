using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>Where <see cref="CodeReferenceResolver"/> looks for assemblies.</summary>
public sealed class CodeReferenceOptions
{
    /// <summary>
    /// The .NET install whose <c>packs</c> (and <c>shared</c>, as a fallback) provide framework
    /// assemblies. When set, only this install is searched. Otherwise <c>DOTNET_ROOT</c>, the
    /// <c>dotnet</c> host's folder and the running runtime's install are.
    /// </summary>
    public string? DotnetRoot { get; set; }

    /// <summary>The NuGet global packages folder. Defaults to <c>NUGET_PACKAGES</c>, then <c>~/.nuget/packages</c>.</summary>
    public string? PackagesDirectory { get; set; }

    /// <summary>The directory relative project and assembly paths are resolved against (usually where the generated project lives). Defaults to the current directory.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>Folders searched for name-only assembly references (<c>{folder}/{Name}.dll</c>).</summary>
    public List<string> SearchDirectories { get; set; } = [];

    /// <summary>Also resolve name-only assembly references to assemblies already loaded in this process (e.g. a host's own model library).</summary>
    public bool SearchLoadedAssemblies { get; set; } = true;

    /// <summary>Built outputs for project references, by project path as written in the spec. Otherwise the newest <c>bin/*/{tfm}/{Project}.dll</c> is used.</summary>
    public Dictionary<string, string> ProjectOutputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Extra assembly files to reference, beyond the spec's <see cref="CodeAssembly.References"/>.</summary>
    public List<string> AdditionalAssemblyPaths { get; set; } = [];

    /// <summary>Extra metadata references, e.g. an in-memory assembly.</summary>
    public List<MetadataReference> AdditionalReferences { get; set; } = [];

    /// <summary>Logs what was resolved from where: a Debug summary, each file at Trace. <see cref="CodeCompiler"/> uses <see cref="CodeCompileOptions.Logger"/> when this is <see langword="null"/>.</summary>
    public ILogger? Logger { get; set; }

    /// <summary>These options, or a shallow copy with <paramref name="directory"/> as <see cref="BaseDirectory"/> when none is set.</summary>
    internal CodeReferenceOptions WithDefaultBaseDirectory(string directory)
    {
        if (BaseDirectory is not null)
            return this;
        var copy = (CodeReferenceOptions)MemberwiseClone();
        copy.BaseDirectory = directory;
        return copy;
    }
}

/// <summary>Where a <see cref="ResolvedReference"/> came from.</summary>
public enum CodeReferenceSource
{
    /// <summary>A reference assembly from an SDK targeting pack (<c>packs/Microsoft.NETCore.App.Ref</c>).</summary>
    TargetingPack,
    /// <summary>An implementation assembly from an installed runtime, used when no targeting pack is available.</summary>
    Runtime,
    /// <summary>A NuGet package in the global packages folder.</summary>
    Package,
    /// <summary>A project's build output.</summary>
    Project,
    /// <summary>An assembly reference from the spec.</summary>
    Assembly,
    /// <summary>One of <see cref="CodeReferenceOptions.AdditionalAssemblyPaths"/>.</summary>
    Additional
}

/// <summary>An assembly file a compilation references.</summary>
/// <param name="Path">The file.</param>
/// <param name="Source">Where it came from.</param>
/// <param name="SpecPath">The spec reference it resolves, e.g. <c>References[0]</c>; <see langword="null"/> for the framework and additional files.</param>
public sealed record ResolvedReference(string Path, CodeReferenceSource Source, string? SpecPath);

/// <summary>The assemblies a spec compiles against.</summary>
public sealed class ResolvedReferences
{
    private static readonly ConcurrentDictionary<(string Path, DateTime Stamp), MetadataReference> Cache = new();

    internal ResolvedReferences(string targetFramework, IReadOnlyList<ResolvedReference> files, IReadOnlyList<MetadataReference> additional)
    {
        TargetFramework = targetFramework;
        Files = files;
        AdditionalReferences = additional;
    }

    /// <summary>The target framework the references were resolved for.</summary>
    public string TargetFramework { get; }

    /// <summary>Every resolved file, framework first.</summary>
    public IReadOnlyList<ResolvedReference> Files { get; }

    /// <summary><see cref="CodeReferenceOptions.AdditionalReferences"/>, passed through.</summary>
    public IReadOnlyList<MetadataReference> AdditionalReferences { get; }

    /// <summary>The files a compiled assembly may load at run time: everything except framework assemblies, which the runtime provides.</summary>
    public IEnumerable<string> LoadablePaths
        => Files.Where(f => f.Source is not (CodeReferenceSource.TargetingPack or CodeReferenceSource.Runtime)).Select(f => f.Path);

    /// <summary>
    /// Metadata references for the compiler. They are cached per file and timestamp, since
    /// reading the framework's ~170 assemblies is most of a small compile's cost.
    /// </summary>
    public IReadOnlyList<MetadataReference> ToMetadataReferences()
        => Files
            .Select(f => Cache.GetOrAdd((f.Path, File.GetLastWriteTimeUtc(f.Path)), key => MetadataReference.CreateFromFile(key.Path)))
            .Concat(AdditionalReferences)
            .ToList();
}

/// <summary>
/// Turns a spec's <see cref="CodeAssembly.References"/> into assembly files for a target
/// framework, deterministically:
/// <list type="bullet">
/// <item>The framework comes from the SDK's reference assemblies
/// (<c>packs/Microsoft.NETCore.App.Ref/{version}/ref/{tfm}</c>), not from whatever the host
/// happens to run on. Without an SDK it falls back to the installed runtime, with a
/// <see cref="CodeDiagnosticIds.FrameworkFromRuntime"/> info.</item>
/// <item>Framework references (<c>Microsoft.AspNetCore.App</c>) resolve the same way.</item>
/// <item>Packages come from the NuGet global packages folder: <c>ref/</c> before <c>lib/</c>,
/// with the closest compatible framework folder. Their dependencies aren't followed, so add
/// those as references too.</item>
/// <item>Projects resolve to their built output, which must exist.</item>
/// <item>Assemblies resolve by path, then <see cref="CodeReferenceOptions.SearchDirectories"/>,
/// then already-loaded assemblies.</item>
/// </list>
/// </summary>
public sealed partial class CodeReferenceResolver
{
    private const string CoreFramework = "Microsoft.NETCore.App";
    private readonly CodeReferenceOptions _options;
    private readonly ILogger _logger;

    /// <summary>Creates a resolver.</summary>
    public CodeReferenceResolver(CodeReferenceOptions? options = null)
        : this(options, null)
    {
    }

    internal CodeReferenceResolver(CodeReferenceOptions? options, ILogger? fallbackLogger)
    {
        _options = options ?? new CodeReferenceOptions();
        _logger = (_options.Logger ?? fallbackLogger).OrNull();
    }

    [GeneratedRegex(@"^net(?<major>\d+)\.(?<minor>\d+)(-.+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ModernFramework();

    [GeneratedRegex(@"^(?<kind>net|netcoreapp|netstandard)(?<major>\d+)\.(?<minor>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex FolderFramework();

    /// <summary>
    /// Parses a <c>netX.Y</c> moniker (optionally with a platform, <c>net10.0-windows</c>).
    /// Only these can be compiled in memory.
    /// </summary>
    public static bool TryParseTargetFramework(string? targetFramework, out Version version, out string baseMoniker)
    {
        version = new Version();
        baseMoniker = string.Empty;
        var match = targetFramework is null ? Match.Empty : ModernFramework().Match(targetFramework);
        if (!match.Success)
            return false;
        version = new Version(int.Parse(match.Groups["major"].Value), int.Parse(match.Groups["minor"].Value));
        baseMoniker = $"net{version.Major}.{version.Minor}";
        return version.Major >= 5;
    }

    /// <summary>Resolves every reference of <paramref name="assembly"/> for <paramref name="targetFramework"/>. Unresolved ones are errors with their spec path.</summary>
    public CodeResult<ResolvedReferences> Resolve(CodeAssembly assembly, string targetFramework)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var start = Stopwatch.GetTimestamp();
        var (resolved, diagnostics) = ResolveCore(assembly, targetFramework);
        var result = new CodeResult<ResolvedReferences>(diagnostics.Any(d => d.Severity == CodeDiagnosticSeverity.Error) ? null : resolved, diagnostics);
        _logger.LogDiagnostics(result.Diagnostics);
        if (result.Value is { } value && _logger.IsEnabled(LogLevel.Trace))
            foreach (var file in value.Files)
                _logger.LogTrace("Reference {Path} ({Source}{SpecPath}).", file.Path, file.Source, file.SpecPath is null ? string.Empty : ", " + file.SpecPath);
        _logger.LogStage(CodeDiagnosticStage.Resolve, assembly.Name, result, start, $"{result.Value?.Files.Count ?? 0} file(s) for {targetFramework}");
        return result;
    }

    /// <summary>
    /// Resolves what it can: the references found, even when others weren't (then
    /// <see cref="ResolvedReferences"/> is <see langword="null"/> only for an unsupported framework).
    /// The parser uses this to bind as much as possible.
    /// </summary>
    internal (ResolvedReferences? References, List<CodeDiagnostic> Diagnostics) ResolveCore(CodeAssembly assembly, string targetFramework)
    {
        List<CodeDiagnostic> diagnostics = [];
        if (!TryParseTargetFramework(targetFramework, out var version, out var moniker))
        {
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.UnsupportedTargetFramework, CodeDiagnosticSeverity.Error,
                $"'{targetFramework}' can't be compiled in memory; use a netX.Y target framework (net5.0 or later).", "TargetFrameworks"));
            return (null, diagnostics);
        }

        List<ResolvedReference> files = [];
        ResolveFramework(CoreFramework, version, moniker, files, diagnostics, "TargetFrameworks");

        for (var i = 0; i < assembly.References.Count; i++)
        {
            var path = $"References[{i}]";
            switch (assembly.References[i])
            {
                case CodeFrameworkReference framework:
                    ResolveFramework(framework.Name, version, moniker, files, diagnostics, path);
                    break;
                case CodePackageReference package:
                    ResolvePackage(package, version, moniker, files, diagnostics, path);
                    break;
                case CodeProjectReference project:
                    ResolveProject(project, moniker, files, diagnostics, path);
                    break;
                case CodeAssemblyReference reference:
                    ResolveAssembly(reference, files, diagnostics, path);
                    break;
            }
        }

        foreach (var extra in _options.AdditionalAssemblyPaths)
        {
            var full = FullPath(extra);
            if (File.Exists(full))
                files.Add(new ResolvedReference(full, CodeReferenceSource.Additional, null));
            else
                diagnostics.Add(Unresolved($"Additional assembly '{extra}' doesn't exist.", null));
        }

        var distinct = files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        return (new ResolvedReferences(targetFramework, distinct, _options.AdditionalReferences), diagnostics);
    }

    #region Frameworks
    private void ResolveFramework(string name, Version version, string moniker, List<ResolvedReference> files, List<CodeDiagnostic> diagnostics, string specPath)
    {
        var roots = DotnetRoots().ToList();
        foreach (var root in roots)
        {
            var refDirectory = VersionDirectories(Path.Combine(root, "packs", name + ".Ref"), version)
                .Select(d => Path.Combine(d, "ref", moniker))
                .FirstOrDefault(Directory.Exists);
            if (refDirectory is not null)
            {
                files.AddRange(Directory.EnumerateFiles(refDirectory, "*.dll").Order(StringComparer.OrdinalIgnoreCase)
                    .Select(f => new ResolvedReference(f, CodeReferenceSource.TargetingPack, null)));
                return;
            }
        }

        foreach (var root in roots)
        {
            var runtime = VersionDirectories(Path.Combine(root, "shared", name), version).FirstOrDefault();
            if (runtime is null)
                continue;
            files.AddRange(Directory.EnumerateFiles(runtime, "*.dll").Where(HasMetadata).Order(StringComparer.OrdinalIgnoreCase)
                .Select(f => new ResolvedReference(f, CodeReferenceSource.Runtime, null)));
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.FrameworkFromRuntime, CodeDiagnosticSeverity.Info,
                $"No {name} targeting pack for {moniker}; compiling against the runtime in {runtime}. Install the .NET SDK for reference assemblies.", specPath));
            return;
        }

        diagnostics.Add(Unresolved($"Neither a targeting pack nor a runtime for {name} {moniker} was found under {string.Join(", ", roots)}.", specPath));
    }

    /// <summary>The installs to search: only <see cref="CodeReferenceOptions.DotnetRoot"/> when set, otherwise the usual places.</summary>
    private IEnumerable<string> DotnetRoots()
    {
        if (_options.DotnetRoot is not null)
            return Directory.Exists(_options.DotnetRoot) ? [Path.GetFullPath(_options.DotnetRoot)] : [];

        IEnumerable<string?> Candidates()
        {
            yield return Environment.GetEnvironmentVariable("DOTNET_ROOT");
            var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(host))
                yield return Path.GetDirectoryName(host);
            // The runtime lives in {root}/shared/Microsoft.NETCore.App/{version}/.
            yield return Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        }

        return Candidates()
            .OfType<string>()
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Subdirectories named like versions with the given major.minor, newest first.</summary>
    private static IEnumerable<string> VersionDirectories(string parent, Version version)
    {
        if (!Directory.Exists(parent))
            return [];
        return Directory.EnumerateDirectories(parent)
            .Select(d => (Directory: d, Version: ParseVersion(Path.GetFileName(d))))
            .Where(d => d.Version is not null && d.Version.Major == version.Major && d.Version.Minor == version.Minor)
            .OrderByDescending(d => d.Version)
            .ThenBy(d => Path.GetFileName(d.Directory).Contains('-'))
            .Select(d => d.Directory);
    }

    private static bool HasMetadata(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            return reader.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
    #endregion

    #region Packages
    private void ResolvePackage(CodePackageReference package, Version version, string moniker, List<ResolvedReference> files, List<CodeDiagnostic> diagnostics, string specPath)
    {
        var root = _options.PackagesDirectory
            ?? Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var idDirectory = Path.Combine(root, package.Id.ToLowerInvariant());
        if (!Directory.Exists(idDirectory))
        {
            diagnostics.Add(Unresolved($"Package '{package.Id}' isn't in {root}. Restore it first (e.g. build the generated project once).", specPath));
            return;
        }

        var packageDirectory = PickPackageVersion(idDirectory, package.Version, out var floating);
        if (packageDirectory is null)
        {
            diagnostics.Add(Unresolved($"Package '{package.Id}' {package.Version} isn't in {root}.", specPath));
            return;
        }
        if (floating)
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.PackageVersionResolved, CodeDiagnosticSeverity.Info,
                $"Package '{package.Id}' {package.Version} resolved to {Path.GetFileName(packageDirectory)}.", specPath));

        var assets = new[] { "ref", "lib" }
            .Select(kind => BestFrameworkFolder(Path.Combine(packageDirectory, kind), version, moniker))
            .FirstOrDefault(d => d is not null && Directory.EnumerateFiles(d, "*.dll").Any());
        if (assets is null)
        {
            diagnostics.Add(Unresolved($"Package '{package.Id}' {Path.GetFileName(packageDirectory)} has no assemblies for {moniker}.", specPath));
            return;
        }
        files.AddRange(Directory.EnumerateFiles(assets, "*.dll").Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => new ResolvedReference(f, CodeReferenceSource.Package, specPath)));
    }

    /// <summary>The installed version folder: the exact version, else the highest match for a wildcard (<c>1.2.*</c>) or range.</summary>
    private static string? PickPackageVersion(string idDirectory, string requested, out bool floating)
    {
        floating = false;
        var exact = Path.Combine(idDirectory, requested.Trim().ToLowerInvariant());
        if (Directory.Exists(exact))
            return exact;

        var installed = Directory.EnumerateDirectories(idDirectory)
            .Select(d => (Directory: d, Name: Path.GetFileName(d)))
            .Select(d => (d.Directory, d.Name, Version: ParseVersion(d.Name.Split('-')[0])))
            .Where(d => d.Version is not null)
            .OrderByDescending(d => d.Version)
            .ThenBy(d => d.Name.Contains('-'))
            .ToList();

        var text = requested.Trim();
        if (text.Contains('*'))
        {
            floating = true;
            var prefix = text[..text.IndexOf('*')].TrimEnd('.');
            return installed.FirstOrDefault(d => prefix.Length == 0 || d.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Directory;
        }
        if (text.StartsWith('[') || text.StartsWith('('))
        {
            floating = true;
            return installed.FirstOrDefault().Directory;
        }
        return null;
    }

    /// <summary>
    /// The folder under <c>lib</c>/<c>ref</c> closest to the target: the exact <c>netX.Y</c>, else the
    /// highest lower <c>netX.Y</c>/<c>netcoreappX.Y</c>, else the highest <c>netstandard</c>.
    /// </summary>
    private static string? BestFrameworkFolder(string assetsDirectory, Version target, string moniker)
    {
        if (!Directory.Exists(assetsDirectory))
            return null;
        var folders = Directory.EnumerateDirectories(assetsDirectory)
            .Select(d => (Directory: d, Match: FolderFramework().Match(Path.GetFileName(d))))
            .Where(d => d.Match.Success)
            .Select(d => (d.Directory, Kind: d.Match.Groups["kind"].Value.ToLowerInvariant(),
                Version: new Version(int.Parse(d.Match.Groups["major"].Value), int.Parse(d.Match.Groups["minor"].Value))))
            .ToList();

        var exact = folders.FirstOrDefault(f => string.Equals(Path.GetFileName(f.Directory), moniker, StringComparison.OrdinalIgnoreCase));
        if (exact.Directory is not null)
            return exact.Directory;

        var compatible = folders
            .Where(f => f.Kind is "net" or "netcoreapp" && f.Version <= target && (f.Kind == "netcoreapp" || f.Version.Major >= 5))
            .OrderByDescending(f => f.Version)
            .Concat(folders.Where(f => f.Kind == "netstandard").OrderByDescending(f => f.Version))
            .FirstOrDefault();
        return compatible.Directory;
    }
    #endregion

    #region Projects and assemblies
    private void ResolveProject(CodeProjectReference project, string moniker, List<ResolvedReference> files, List<CodeDiagnostic> diagnostics, string specPath)
    {
        if (_options.ProjectOutputs.TryGetValue(project.Path, out var mapped) || _options.ProjectOutputs.TryGetValue(FullPath(project.Path), out mapped))
        {
            var output = FullPath(mapped);
            if (File.Exists(output))
            {
                files.Add(new ResolvedReference(output, CodeReferenceSource.Project, specPath));
                return;
            }
            diagnostics.Add(Unresolved($"The output given for project '{project.Path}' doesn't exist: {output}.", specPath));
            return;
        }

        var projectFile = FullPath(project.Path);
        var bin = Path.Combine(Path.GetDirectoryName(projectFile) ?? ".", "bin");
        var name = Path.GetFileNameWithoutExtension(projectFile) + ".dll";
        var built = Directory.Exists(bin)
            ? Directory.EnumerateFiles(bin, name, SearchOption.AllDirectories)
                .Where(f => string.Equals(Path.GetFileName(Path.GetDirectoryName(f)), moniker, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault()
            : null;
        if (built is null)
        {
            diagnostics.Add(Unresolved($"Project '{project.Path}' has no built {moniker} output under {bin}. Build it, or map it in ProjectOutputs.", specPath));
            return;
        }
        files.Add(new ResolvedReference(built, CodeReferenceSource.Project, specPath));
    }

    private void ResolveAssembly(CodeAssemblyReference reference, List<ResolvedReference> files, List<CodeDiagnostic> diagnostics, string specPath)
    {
        if (reference.Path is not null)
        {
            var full = FullPath(reference.Path);
            if (File.Exists(full))
            {
                files.Add(new ResolvedReference(full, CodeReferenceSource.Assembly, specPath));
                return;
            }
        }

        var searched = _options.SearchDirectories
            .Select(d => Path.Combine(FullPath(d), reference.Name + ".dll"))
            .FirstOrDefault(File.Exists);
        if (searched is not null)
        {
            files.Add(new ResolvedReference(searched, CodeReferenceSource.Assembly, specPath));
            return;
        }

        if (_options.SearchLoadedAssemblies)
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                .FirstOrDefault(reference.Matches);
            if (loaded is not null)
            {
                files.Add(new ResolvedReference(loaded.Location, CodeReferenceSource.Assembly, specPath));
                return;
            }
        }

        var where = reference.Path is null ? "by name" : $"at {reference.Path} or by name";
        diagnostics.Add(Unresolved($"Assembly '{reference.Name}' wasn't found {where}. Set its Path, or add a search directory.", specPath));
    }
    #endregion

    private string FullPath(string path)
        => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(_options.BaseDirectory ?? Directory.GetCurrentDirectory(), path));

    private static Version? ParseVersion(string text)
        => Version.TryParse(text.Split('-')[0], out var version) ? version : null;

    private static CodeDiagnostic Unresolved(string message, string? specPath)
        => new(CodeDiagnosticIds.UnresolvedReference, CodeDiagnosticSeverity.Error, message, specPath);
}
