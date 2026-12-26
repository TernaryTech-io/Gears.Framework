using System.Runtime.InteropServices;
using Gears.Code.Tests.Fixtures;

namespace Gears.Code.Tests;

public sealed class ReferenceResolverTests : IDisposable
{
    /// <summary>Any managed assembly will do as a stand-in for a package's or project's output.</summary>
    private static readonly string ManagedDll = typeof(ColumnAttribute).Assembly.Location;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "gears-code-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private string Place(string relativePath, string? source = null)
    {
        var path = Path.Combine(_directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(source ?? ManagedDll, path, overwrite: true);
        path = Path.GetFullPath(path);
        return path;
    }

    private static CodeResult<ResolvedReferences> Resolve(CodeAssembly assembly, CodeReferenceOptions? options = null, string targetFramework = "net10.0")
        => new CodeReferenceResolver(options).Resolve(assembly, targetFramework);

    [Theory]
    [InlineData("net10.0", true, "net10.0")]
    [InlineData("net9.0", true, "net9.0")]
    [InlineData("net8.0-windows", true, "net8.0")]
    [InlineData("netstandard2.0", false, "")]
    [InlineData("netcoreapp3.1", false, "")]
    [InlineData("net48", false, "")]
    public void TryParseTargetFramework(string moniker, bool supported, string baseMoniker)
    {
        Assert.Equal(supported, CodeReferenceResolver.TryParseTargetFramework(moniker, out _, out var parsed));
        if (supported)
            Assert.Equal(baseMoniker, parsed);
    }

    [Theory]
    [InlineData("net10.0")]
    [InlineData("net9.0")]
    public void Framework_ComesFromTheTargetingPack(string targetFramework)
    {
        var result = Resolve(CodeAssembly.Create("X"), targetFramework: targetFramework);
        Assert.SkipUnless(result.Success, $"No {targetFramework} targeting pack is installed.");

        var runtime = Assert.Single(result.Value!.Files, f => Path.GetFileName(f.Path) == "System.Runtime.dll");
        Assert.Equal(CodeReferenceSource.TargetingPack, runtime.Source);
        Assert.Contains(Path.Combine("ref", targetFramework), runtime.Path);
        Assert.Empty(result.Value.LoadablePaths);
    }

    [Fact]
    public void Framework_FallsBackToTheRuntime_WhenThereIsNoTargetingPack()
    {
        var runtimeVersion = Path.GetFileName(RuntimeEnvironment.GetRuntimeDirectory().TrimEnd(Path.DirectorySeparatorChar));
        var shared = Path.Combine("dotnet", "shared", "Microsoft.NETCore.App", runtimeVersion);
        Place(Path.Combine(shared, "System.Runtime.dll"), typeof(object).Assembly.Location.Replace("System.Private.CoreLib.dll", "System.Runtime.dll"));
        File.WriteAllBytes(Path.Combine(_directory, shared, "native.dll"), [0x4D, 0x5A, 0, 0]);
        var moniker = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

        var result = Resolve(CodeAssembly.Create("X"), new CodeReferenceOptions { DotnetRoot = Path.Combine(_directory, "dotnet") }, moniker);

        Assert.True(result.Success, result.ToString());
        var file = Assert.Single(result.Value!.Files);
        Assert.Equal(CodeReferenceSource.Runtime, file.Source);
        Assert.Equal("System.Runtime.dll", Path.GetFileName(file.Path));
        Assert.Equal(CodeDiagnosticIds.FrameworkFromRuntime, Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void Framework_MissingEverywhere_IsAnError()
    {
        var result = Resolve(CodeAssembly.Create("X"), new CodeReferenceOptions { DotnetRoot = _directory });

        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, Assert.Single(result.Errors).Id);
    }

    [Fact]
    public void FrameworkReference_ResolvesItsTargetingPack()
    {
        var assembly = CodeAssembly.Create("Web").HasReference(new CodeFrameworkReference("Microsoft.AspNetCore.App"));

        var result = Resolve(assembly);
        Assert.SkipUnless(result.Success, "No ASP.NET Core targeting pack is installed.");

        Assert.Contains(result.Value!.Files, f => Path.GetFileName(f.Path) == "Microsoft.AspNetCore.Http.Abstractions.dll");
    }

    private CodeReferenceOptions PackageOptions() => new() { PackagesDirectory = Path.Combine(_directory, "packages") };

    [Fact]
    public void Packages_PreferRefAssets_ThenTheClosestFramework()
    {
        Place("packages/acme.models/1.2.3/lib/netstandard2.0/Acme.Models.dll");
        Place("packages/acme.models/1.2.3/lib/net8.0/Acme.Models.dll");
        Place("packages/acme.models/1.2.3/lib/net11.0/Acme.Models.dll");
        var assembly = CodeAssembly.Create("X").HasReference(new CodePackageReference("Acme.Models", "1.2.3"));

        var lib = Resolve(assembly, PackageOptions()).GetValueOrThrow();
        Assert.Contains(Path.Combine("lib", "net8.0"), Assert.Single(lib.Files, f => f.Source == CodeReferenceSource.Package).Path);

        Place("packages/acme.models/1.2.3/ref/net10.0/Acme.Models.dll");
        var reference = Resolve(assembly, PackageOptions()).GetValueOrThrow();
        var package = Assert.Single(reference.Files, f => f.Source == CodeReferenceSource.Package);
        Assert.Contains(Path.Combine("ref", "net10.0"), package.Path);
        Assert.Equal("References[0]", package.SpecPath);
        Assert.Contains(package.Path, reference.LoadablePaths);
    }

    [Fact]
    public void Packages_FallBackToNetStandard()
    {
        Place("packages/acme.models/1.2.3/lib/netstandard2.0/Acme.Models.dll");
        Place("packages/acme.models/1.2.3/lib/netstandard2.1/Acme.Models.dll");
        var assembly = CodeAssembly.Create("X").HasReference(new CodePackageReference("Acme.Models", "1.2.3"));

        var resolved = Resolve(assembly, PackageOptions()).GetValueOrThrow();

        Assert.Contains("netstandard2.1", Assert.Single(resolved.Files, f => f.Source == CodeReferenceSource.Package).Path);
    }

    [Fact]
    public void Packages_WildcardsPickTheHighestInstalledMatch()
    {
        Place("packages/acme.models/1.2.3/lib/net8.0/Acme.Models.dll");
        Place("packages/acme.models/1.10.0/lib/net8.0/Acme.Models.dll");
        Place("packages/acme.models/2.0.0/lib/net8.0/Acme.Models.dll");
        var assembly = CodeAssembly.Create("X").HasReference(new CodePackageReference("Acme.Models", "1.*"));

        var result = Resolve(assembly, PackageOptions());

        Assert.Contains(Path.Combine("1.10.0", "lib"), Assert.Single(result.Value!.Files, f => f.Source == CodeReferenceSource.Package).Path);
        Assert.Equal(CodeDiagnosticIds.PackageVersionResolved, Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void Packages_Missing_AreErrors()
    {
        Place("packages/acme.models/1.2.3/lib/net8.0/Acme.Models.dll");

        var noPackage = Resolve(CodeAssembly.Create("X").HasReference(new CodePackageReference("Other", "1.0.0")), PackageOptions());
        var noVersion = Resolve(CodeAssembly.Create("X").HasReference(new CodePackageReference("Acme.Models", "9.9.9")), PackageOptions());

        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, Assert.Single(noPackage.Errors).Id);
        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, Assert.Single(noVersion.Errors).Id);
    }

    [Fact]
    public void Projects_ResolveToTheirBuildOutput_OrAMappedFile()
    {
        Place("src/Acme.Core/bin/Debug/net10.0/Acme.Core.dll");
        File.WriteAllText(Path.Combine(_directory, "src/Acme.Core/Acme.Core.csproj"), "<Project />");
        var assembly = CodeAssembly.Create("X").HasReference(new CodeProjectReference("src/Acme.Core/Acme.Core.csproj"));

        var built = Resolve(assembly, new CodeReferenceOptions { BaseDirectory = _directory }).GetValueOrThrow();
        Assert.Contains(built.Files, f => f.Source == CodeReferenceSource.Project && f.Path.EndsWith("Acme.Core.dll"));

        var mapped = Place("elsewhere/Acme.Core.dll");
        var options = new CodeReferenceOptions { BaseDirectory = _directory, ProjectOutputs = { ["src/Acme.Core/Acme.Core.csproj"] = mapped } };
        Assert.Contains(Resolve(assembly, options).GetValueOrThrow().Files, f => f.Path == mapped);

        var unbuilt = CodeAssembly.Create("X").HasReference(new CodeProjectReference("src/Missing/Missing.csproj"));
        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, Assert.Single(Resolve(unbuilt, new CodeReferenceOptions { BaseDirectory = _directory }).Errors).Id);
    }

    [Fact]
    public void Assemblies_ResolveByPath_SearchDirectory_OrLoadedAssembly()
    {
        var byPath = Place("lib/Acme.Legacy.dll");
        var withPath = CodeAssembly.Create("X").HasReference(new CodeAssemblyReference("Acme.Legacy", "lib/Acme.Legacy.dll"));
        Assert.Contains(Resolve(withPath, new CodeReferenceOptions { BaseDirectory = _directory }).GetValueOrThrow().Files, f => f.Path == byPath);

        var byName = CodeAssembly.Create("X").HasReference(new CodeAssemblyReference("Acme.Legacy"));
        var searched = Resolve(byName, new CodeReferenceOptions { SearchDirectories = { Path.Combine(_directory, "lib") } }).GetValueOrThrow();
        Assert.Contains(searched.Files, f => f.Path == byPath);

        var loaded = CodeAssembly.Create("X").HasReference(new CodeAssemblyReference(typeof(ColumnAttribute).Assembly.GetName().Name!));
        Assert.Contains(Resolve(loaded).GetValueOrThrow().Files, f => f.Path == ManagedDll);

        var notLoaded = Resolve(loaded, new CodeReferenceOptions { SearchLoadedAssemblies = false });
        Assert.Equal(CodeDiagnosticIds.UnresolvedReference, Assert.Single(notLoaded.Errors).Id);
    }

    [Fact]
    public void MetadataReferences_AreCachedPerFile()
    {
        var first = Resolve(CodeAssembly.Create("X")).GetValueOrThrow().ToMetadataReferences();
        var second = Resolve(CodeAssembly.Create("Y")).GetValueOrThrow().ToMetadataReferences();

        Assert.Same(first[0], second[0]);
    }
}
