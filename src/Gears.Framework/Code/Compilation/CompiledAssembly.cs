using System.Reflection;
using System.Runtime.Loader;

namespace Gears.Code;

/// <summary>
/// A spec compiled in memory: the assembly image, PDB and XML docs, the code it was built from,
/// and the references it needs at run time.
/// </summary>
public sealed class CompiledAssembly
{
    internal CompiledAssembly(string name, string targetFramework, byte[] image, byte[]? pdb, string? documentation,
        GeneratedCode code, ResolvedReferences references)
    {
        Name = name;
        TargetFramework = targetFramework;
        Image = image;
        Pdb = pdb;
        Documentation = documentation;
        Code = code;
        References = references;
    }

    /// <summary>The assembly name.</summary>
    public string Name { get; }

    /// <summary>The framework it was compiled for.</summary>
    public string TargetFramework { get; }

    /// <summary>The assembly (<c>.dll</c>) bytes.</summary>
    public byte[] Image { get; }

    /// <summary>The portable PDB bytes, if emitted.</summary>
    public byte[]? Pdb { get; }

    /// <summary>The XML documentation, if emitted.</summary>
    public string? Documentation { get; }

    /// <summary>The generated code that was compiled.</summary>
    public GeneratedCode Code { get; }

    /// <summary>The references it was compiled against.</summary>
    public ResolvedReferences References { get; }

    /// <summary>
    /// Loads the assembly into <paramref name="context"/> (the default context when
    /// <see langword="null"/>). It stays loaded for the life of that context; use
    /// <see cref="LoadCollectible"/> to be able to unload it.
    /// </summary>
    public Assembly Load(AssemblyLoadContext? context = null)
    {
        context ??= AssemblyLoadContext.Default;
        using var image = new MemoryStream(Image, writable: false);
        using var pdb = Pdb is null ? null : new MemoryStream(Pdb, writable: false);
        return context.LoadFromStream(image, pdb);
    }

    /// <summary>
    /// Loads the assembly into a new collectible <see cref="CodeLoadContext"/>. Dispose the
    /// context to unload it. Assemblies the host already loaded (e.g. the library defining a base
    /// class) are shared, so types keep their identity: a generated class can be cast to a host
    /// interface.
    /// </summary>
    public CodeLoadContext LoadCollectible()
    {
        var context = new CodeLoadContext(Name, References.LoadablePaths);
        context.Assembly = Load(context);
        return context;
    }

    /// <summary>Writes <c>{Name}.dll</c>, and <c>.pdb</c>/<c>.xml</c> when present, to <paramref name="directory"/>.</summary>
    /// <returns>The path of the <c>.dll</c>.</returns>
    public string SaveTo(string directory)
    {
        Directory.CreateDirectory(directory);
        var dll = Path.Combine(directory, Name + ".dll");
        File.WriteAllBytes(dll, Image);
        if (Pdb is not null)
            File.WriteAllBytes(Path.ChangeExtension(dll, ".pdb"), Pdb);
        if (Documentation is not null)
            File.WriteAllText(Path.ChangeExtension(dll, ".xml"), Documentation);
        return dll;
    }
}

/// <summary>
/// A collectible load context for a <see cref="CompiledAssembly"/>. It shares every assembly
/// already loaded in the default context and loads other references from their resolved files.
/// Dispose it to unload; the unload completes once nothing references its types.
/// </summary>
public sealed class CodeLoadContext : AssemblyLoadContext, IDisposable
{
    private readonly Dictionary<string, string> _paths;
    private bool _disposed;

    internal CodeLoadContext(string name, IEnumerable<string> loadablePaths) : base($"Gears.Code:{name}", isCollectible: true)
    {
        _paths = loadablePaths
            .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The compiled assembly.</summary>
    public Assembly Assembly { get; internal set; } = null!;

    /// <summary>Finds a type in the compiled assembly by full name, e.g. <c>CsvParsing.ParsedEntity</c>.</summary>
    /// <exception cref="TypeLoadException">There's no such type.</exception>
    public Type GetType(string fullName)
        => Assembly.GetType(fullName, throwOnError: true)!;

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Share what the host has loaded, so types like a host base class keep their identity.
        var shared = Default.Assemblies.FirstOrDefault(a => AssemblyName.ReferenceMatchesDefinition(assemblyName, a.GetName()));
        if (shared is not null)
            return shared;
        if (assemblyName.Name is not null && _paths.TryGetValue(assemblyName.Name, out var path))
            return LoadFromAssemblyPath(path);
        return null;
    }

    /// <summary>Starts unloading.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Unload();
    }
}
