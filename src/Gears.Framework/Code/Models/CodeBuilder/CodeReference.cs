using System.Reflection;
using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// Something generated code depends on: a NuGet package, a project, an assembly or a shared
/// framework. Used to write the generated .csproj and to resolve metadata references when
/// compiling. Records, so duplicates compare equal.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "Kind")]
[JsonDerivedType(typeof(CodePackageReference), "Package")]
[JsonDerivedType(typeof(CodeProjectReference), "Project")]
[JsonDerivedType(typeof(CodeAssemblyReference), "Assembly")]
[JsonDerivedType(typeof(CodeFrameworkReference), "Framework")]
public abstract record CodeReference
{
    /// <summary>
    /// A reference to the assembly that defines <paramref name="type"/>, by assembly name.
    /// </summary>
    /// <param name="type">A type in the assembly.</param>
    /// <param name="includePath">
    /// Also record the file it was loaded from. Off by default: the path is machine-specific, and
    /// the compiler can find loaded assemblies by name.
    /// </param>
    public static CodeAssemblyReference ToAssemblyOf(Type type, bool includePath = false)
    {
        ArgumentNullException.ThrowIfNull(type);
        var assembly = type.Assembly;
        var location = includePath && !string.IsNullOrEmpty(assembly.Location) ? assembly.Location : null;
        return new CodeAssemblyReference(assembly.GetName().Name!, location);
    }
}

/// <summary>A NuGet package: <c>&lt;PackageReference Include="Id" Version="Version" /&gt;</c>.</summary>
/// <param name="Id">The package id.</param>
/// <param name="Version">The package version or range.</param>
public sealed record CodePackageReference(string Id, string Version) : CodeReference;

/// <summary>A project: <c>&lt;ProjectReference Include="Path" /&gt;</c>.</summary>
/// <param name="Path">The .csproj path, relative to the generated project.</param>
public sealed record CodeProjectReference(string Path) : CodeReference;

/// <summary>An assembly: <c>&lt;Reference Include="Name" HintPath="Path" /&gt;</c>.</summary>
/// <param name="Name">The assembly name, e.g. <c>MyCompany.Models</c>.</param>
/// <param name="Path">The assembly file, if known. Without it the compiler looks the name up among loaded assemblies.</param>
public sealed record CodeAssemblyReference(
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Path = null) : CodeReference
{
    /// <summary>Whether this names <paramref name="assembly"/>.</summary>
    public bool Matches(Assembly assembly)
        => string.Equals(assembly.GetName().Name, Name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A shared framework: <c>&lt;FrameworkReference Include="Name" /&gt;</c>, e.g. <c>Microsoft.AspNetCore.App</c>.</summary>
/// <param name="Name">The framework name.</param>
public sealed record CodeFrameworkReference(string Name) : CodeReference;
