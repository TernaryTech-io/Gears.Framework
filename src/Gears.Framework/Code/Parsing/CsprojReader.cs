using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Gears.Code;

/// <summary>
/// An SDK-style project as <see cref="CsprojReader"/> read it: the spec header (name, version,
/// frameworks, references) plus what parsing its sources needs.
/// </summary>
public sealed class CodeProject
{
    /// <summary>The project file, absolute.</summary>
    public required string Path { get; init; }

    /// <summary>The folder the project file is in.</summary>
    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>A spec with the project's name, root namespace, version, target frameworks and references, and no types.</summary>
    public required CodeAssembly Assembly { get; init; }

    /// <summary>The evaluated properties, including those from the nearest <c>Directory.Build.props</c>.</summary>
    public required IReadOnlyDictionary<string, string> Properties { get; init; }

    /// <summary>Whether <c>Nullable</c> is <c>enable</c>.</summary>
    public bool Nullable { get; init; }

    /// <summary>Whether <c>ImplicitUsings</c> is enabled.</summary>
    public bool ImplicitUsings { get; init; }

    /// <summary>The namespaces of <c>&lt;Using Include="..." /&gt;</c> items, which the SDK turns into global usings.</summary>
    public List<string> GlobalUsings { get; init; } = [];

    /// <summary>The C# files the project compiles, relative to <see cref="Directory"/> with <c>/</c> separators, in ordinal order.</summary>
    public List<string> SourceFiles { get; init; } = [];
}

/// <summary>
/// Reads an SDK-style <c>.csproj</c> without MSBuild. It understands what
/// <see cref="CsprojGenerator"/> writes and the common hand-written shapes: properties (with
/// <c>$(Name)</c> substituted from the project and the nearest <c>Directory.Build.props</c>),
/// <c>Version</c> or <c>VersionPrefix</c>/<c>VersionSuffix</c>, package versions from the item or
/// the nearest <c>Directory.Packages.props</c>, and the SDK's default compile items minus
/// <c>Compile Remove</c>. Conditions, imports and targets aren't evaluated.
/// </summary>
public static partial class CsprojReader
{
    [GeneratedRegex(@"\$\((?<name>[A-Za-z_][A-Za-z0-9_.\-]*)\)")]
    private static partial Regex PropertyReference();

    [GeneratedRegex(@"^(?<major>\d+)(\.(?<minor>\d+))?(\.(?<patch>\d+))?(\.\d+)?(-(?<label>[^+]+))?(\+.*)?$")]
    private static partial Regex VersionPattern();

    /// <summary>Reads the project file at <paramref name="path"/> and finds its source files.</summary>
    public static CodeResult<CodeProject> Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = System.IO.Path.GetFullPath(path);
        string xml;
        try
        {
            xml = File.ReadAllText(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(null, [Unreadable(full, $"'{path}' can't be read: {e.Message}")]);
        }
        return Parse(xml, full, onDisk: true);
    }

    /// <summary>
    /// Reads project XML in memory, e.g. a generated project. <paramref name="path"/> names the
    /// project (its file name is the default assembly name). Nothing is read from disk: no
    /// <c>Directory.Build.props</c>, <c>Directory.Packages.props</c> or source files; use
    /// <see cref="Read"/> for a project on disk.
    /// </summary>
    public static CodeResult<CodeProject> Parse(string xml, string path)
        => Parse(xml, path, onDisk: false);

    private static CodeResult<CodeProject> Parse(string xml, string path, bool onDisk)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = System.IO.Path.GetFullPath(path);
        List<CodeDiagnostic> diagnostics = [];

        XElement root;
        try
        {
            root = XDocument.Parse(xml).Root ?? throw new XmlException("The project has no root element.");
        }
        catch (XmlException e)
        {
            return new(null, [Unreadable(full, $"'{System.IO.Path.GetFileName(full)}' isn't valid XML: {e.Message}")]);
        }

        var directory = System.IO.Path.GetDirectoryName(full)!;
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MSBuildProjectName"] = System.IO.Path.GetFileNameWithoutExtension(full),
            ["MSBuildProjectFile"] = System.IO.Path.GetFileName(full),
            ["MSBuildProjectDirectory"] = directory,
            ["MSBuildThisFileDirectory"] = directory + System.IO.Path.DirectorySeparatorChar
        };
        if (onDisk && FindAbove(directory, "Directory.Build.props") is { } buildProps && TryLoad(buildProps) is { } buildRoot)
            ReadProperties(buildRoot, properties, buildProps, diagnostics);
        ReadProperties(root, properties, full, diagnostics);

        var assembly = new CodeAssembly { Name = Property(properties, "AssemblyName") ?? properties["MSBuildProjectName"] };
        var rootNamespace = Property(properties, "RootNamespace");
        if (rootNamespace is not null && rootNamespace != assembly.Name)
            assembly.RootNamespace = rootNamespace;

        var frameworks = Property(properties, "TargetFrameworks") ?? Property(properties, "TargetFramework");
        if (frameworks is not null)
            assembly.TargetFrameworks = frameworks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        ReadVersion(assembly, properties, full, diagnostics);

        var packageVersions = onDisk ? CentralPackageVersions(directory, properties, diagnostics) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> usings = [];
        List<string> includes = [];
        List<string> removes = [];
        foreach (var item in root.Elements().Where(e => e.Name.LocalName == "ItemGroup").Elements())
        {
            var include = Evaluate(Attribute(item, "Include"), properties, full, diagnostics);
            var remove = Evaluate(Attribute(item, "Remove"), properties, full, diagnostics);
            switch (item.Name.LocalName)
            {
                case "PackageReference" when include is not null:
                    var version = Evaluate(Attribute(item, "VersionOverride") ?? Attribute(item, "Version") ?? Child(item, "Version"), properties, full, diagnostics)
                        ?? packageVersions.GetValueOrDefault(include);
                    if (version is null)
                    {
                        diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.PackageVersionMissing, CodeDiagnosticSeverity.Warning,
                            $"Package '{include}' has no version in the project or a Directory.Packages.props, so '*' (the highest installed) was used.",
                            $"References[{assembly.References.Count}]") { FilePath = full });
                        version = "*";
                    }
                    assembly.References.Add(new CodePackageReference(include, version));
                    break;
                case "ProjectReference" when include is not null:
                    assembly.References.Add(new CodeProjectReference(include));
                    break;
                case "Reference" when include is not null:
                    var hintPath = Evaluate(Child(item, "HintPath"), properties, full, diagnostics);
                    assembly.References.Add(new CodeAssemblyReference(include.Split(',')[0].Trim(), hintPath));
                    break;
                case "FrameworkReference" when include is not null:
                    assembly.References.Add(new CodeFrameworkReference(include));
                    break;
                case "Using" when include is not null && Attribute(item, "Alias") is null && Attribute(item, "Static") is null:
                    usings.Add(include);
                    break;
                case "Compile":
                    if (include is not null)
                        includes.AddRange(SplitList(include));
                    if (remove is not null)
                        removes.AddRange(SplitList(remove));
                    break;
            }
        }

        var project = new CodeProject
        {
            Path = full,
            Assembly = assembly,
            Properties = properties,
            Nullable = string.Equals(Property(properties, "Nullable"), "enable", StringComparison.OrdinalIgnoreCase),
            ImplicitUsings = Property(properties, "ImplicitUsings") is { } implicitUsings
                && (implicitUsings.Equals("enable", StringComparison.OrdinalIgnoreCase) || implicitUsings.Equals("true", StringComparison.OrdinalIgnoreCase)),
            GlobalUsings = usings
        };
        if (onDisk)
        {
            var defaultItems = !string.Equals(Property(properties, "EnableDefaultCompileItems"), "false", StringComparison.OrdinalIgnoreCase);
            project.SourceFiles.AddRange(FindSources(directory, defaultItems, includes, removes));
        }
        return new(project, diagnostics);
    }

    private static CodeDiagnostic Unreadable(string path, string message)
        => new(CodeDiagnosticIds.ProjectUnreadable, CodeDiagnosticSeverity.Error, message) { FilePath = path };

    #region Properties
    private static void ReadProperties(XElement root, Dictionary<string, string> properties, string file, List<CodeDiagnostic> diagnostics)
    {
        foreach (var property in root.Elements().Where(e => e.Name.LocalName == "PropertyGroup").Elements())
        {
            if (Evaluate(property.Value.Trim(), properties, file, diagnostics) is { } value)
                properties[property.Name.LocalName] = value;
        }
    }

    private static string? Property(Dictionary<string, string> properties, string name)
        => properties.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>Substitutes <c>$(Name)</c> references. Unknown ones and property functions stay as written, with a warning.</summary>
    private static string? Evaluate(string? value, Dictionary<string, string> properties, string file, List<CodeDiagnostic> diagnostics)
    {
        if (value is null || !value.Contains("$(", StringComparison.Ordinal))
            return value;
        var evaluated = PropertyReference().Replace(value, m => properties.TryGetValue(m.Groups["name"].Value, out var known) ? known : m.Value);
        if (evaluated.Contains("$(", StringComparison.Ordinal))
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.UnevaluatedProperty, CodeDiagnosticSeverity.Warning,
                $"'{value}' uses MSBuild properties or functions that can't be evaluated here, so it was kept as '{evaluated}'.") { FilePath = file });
        return evaluated;
    }

    private static void ReadVersion(CodeAssembly assembly, Dictionary<string, string> properties, string file, List<CodeDiagnostic> diagnostics)
    {
        var version = Property(properties, "Version");
        if (version is null && Property(properties, "VersionPrefix") is { } prefix)
            version = Property(properties, "VersionSuffix") is { } suffix ? $"{prefix}-{suffix}" : prefix;
        if (version is null)
            return;

        var match = VersionPattern().Match(version);
        if (!match.Success)
        {
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.UnevaluatedProperty, CodeDiagnosticSeverity.Warning,
                $"Version '{version}' isn't Major.Minor.Patch, so the spec keeps 0.0.0.", "Major") { FilePath = file });
            return;
        }
        assembly.Major = long.Parse(match.Groups["major"].Value);
        assembly.Minor = match.Groups["minor"].Success ? long.Parse(match.Groups["minor"].Value) : 0;
        assembly.Patch = match.Groups["patch"].Success ? long.Parse(match.Groups["patch"].Value) : 0;
        assembly.Released = !match.Groups["label"].Success;
    }

    private static Dictionary<string, string> CentralPackageVersions(string directory, Dictionary<string, string> properties, List<CodeDiagnostic> diagnostics)
    {
        Dictionary<string, string> versions = new(StringComparer.OrdinalIgnoreCase);
        if (FindAbove(directory, "Directory.Packages.props") is not { } file || TryLoad(file) is not { } root)
            return versions;
        foreach (var item in root.Elements().Where(e => e.Name.LocalName == "ItemGroup").Elements().Where(e => e.Name.LocalName == "PackageVersion"))
        {
            if (Attribute(item, "Include") is { } id && Evaluate(Attribute(item, "Version") ?? Child(item, "Version"), properties, file, diagnostics) is { } version)
                versions[id] = version;
        }
        return versions;
    }

    private static string? Attribute(XElement element, string name)
        => element.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value.Trim();

    private static string? Child(XElement element, string name)
        => element.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    private static string? FindAbove(string directory, string fileName)
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            var candidate = System.IO.Path.Combine(current.FullName, fileName);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static XElement? TryLoad(string path)
    {
        try
        {
            return XDocument.Load(path).Root;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }
    #endregion

    #region Source files
    private static IEnumerable<string> SplitList(string items)
        => items.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(i => i.Replace('\\', '/'));

    /// <summary>
    /// The SDK's default compile items (<c>**/*.cs</c>, minus <c>bin/</c>, <c>obj/</c> and dot
    /// folders), plus <c>Compile Include</c>, minus <c>Compile Remove</c>.
    /// </summary>
    private static IEnumerable<string> FindSources(string directory, bool defaultItems, List<string> includes, List<string> removes)
    {
        if (!System.IO.Directory.Exists(directory))
            return [];

        var all = System.IO.Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(directory, f).Replace('\\', '/'))
            .ToList();
        var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (defaultItems)
            included.UnionWith(all.Where(f => !IsDefaultExcluded(f)));
        foreach (var pattern in includes.Select(Glob))
            included.UnionWith(all.Where(f => pattern.IsMatch(f)));
        foreach (var pattern in removes.Select(Glob))
            included.RemoveWhere(f => pattern.IsMatch(f));
        return included.Order(StringComparer.Ordinal);
    }

    private static bool IsDefaultExcluded(string relativePath)
    {
        var segments = relativePath.Split('/');
        return segments[0].Equals("bin", StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals("obj", StringComparison.OrdinalIgnoreCase)
            || segments[..^1].Any(s => s.StartsWith('.'));
    }

    /// <summary>An MSBuild glob as a regex: <c>**</c> spans folders, <c>*</c> and <c>?</c> don't.</summary>
    internal static Regex Glob(string pattern)
    {
        var regex = Regex.Escape(pattern.TrimStart('.', '/'))
            .Replace(@"\*\*/", "(.*/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal);
        return new Regex($"^{regex}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
    #endregion
}
