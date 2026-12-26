using System.Xml.Linq;

namespace Gears.Code.Tests;

public class CsprojTests
{
    private static (XElement Project, CodeResult<GeneratedCode> Result) Generate(CodeAssembly assembly, CodeGenerationOptions? options = null)
    {
        var result = CSharpGenerator.Generate(assembly, options);
        Assert.True(result.Success, result.ToString());
        return (XElement.Parse(result.Value!.Project!.Content), result);
    }

    [Fact]
    public void Project_HasFrameworkNamesVersionAndNullable()
    {
        var assembly = CodeAssembly.Create("Acme.Shop").WithVersion(1, 2, 3).WithRootNamespace("Acme.Shop.Models");

        var (project, result) = Generate(assembly);

        Assert.Equal("Microsoft.NET.Sdk", project.Attribute("Sdk")!.Value);
        Assert.Equal("net10.0", project.Descendants("TargetFramework").Single().Value);
        Assert.Equal("Acme.Shop", project.Descendants("AssemblyName").Single().Value);
        Assert.Equal("Acme.Shop.Models", project.Descendants("RootNamespace").Single().Value);
        Assert.Equal("1.2.3-preview", project.Descendants("Version").Single().Value);
        Assert.Equal("enable", project.Descendants("Nullable").Single().Value);
        Assert.True(GeneratedFile.IsGenerated(result.Value!.Project!.Content));
        Assert.Empty(project.Descendants("ItemGroup"));
    }

    [Fact]
    public void Project_MultipleFrameworks_AndReleasedVersion()
    {
        var assembly = CodeAssembly.Create("Multi").WithVersion(2, 0, 0, released: true).TargetsFrameworks("net9.0", "net10.0");

        var (project, _) = Generate(assembly);

        Assert.Equal("net9.0;net10.0", project.Descendants("TargetFrameworks").Single().Value);
        Assert.Equal("2.0.0", project.Descendants("Version").Single().Value);
    }

    [Fact]
    public void Project_HasAnItemPerReference()
    {
        var assembly = CodeAssembly.Create("Refs")
            .HasReference(new CodePackageReference("Acme.Models", "1.2.3"))
            .HasReference(new CodeProjectReference("../Acme.Core/Acme.Core.csproj"))
            .HasReference(new CodeAssemblyReference("Acme.Legacy", "lib/Acme.Legacy.dll"))
            .HasReference(new CodeFrameworkReference("Microsoft.AspNetCore.App"));

        var (project, result) = Generate(assembly);

        var package = project.Descendants("PackageReference").Single();
        Assert.Equal("Acme.Models", package.Attribute("Include")!.Value);
        Assert.Equal("1.2.3", package.Attribute("Version")!.Value);
        Assert.Equal("../Acme.Core/Acme.Core.csproj", project.Descendants("ProjectReference").Single().Attribute("Include")!.Value);
        Assert.Equal("lib/Acme.Legacy.dll", project.Descendants("Reference").Single().Element("HintPath")!.Value);
        Assert.Equal("Microsoft.AspNetCore.App", project.Descendants("FrameworkReference").Single().Attribute("Include")!.Value);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Project_AssemblyReferenceWithoutPath_Warns()
    {
        var assembly = CodeAssembly.Create("Refs").HasReference(new CodeAssemblyReference("Acme.Models"));

        var (_, result) = Generate(assembly);

        var warning = Assert.Single(result.Warnings);
        Assert.Equal(CodeDiagnosticIds.UnresolvableProjectReference, warning.Id);
        Assert.Equal("References[0]", warning.SpecPath);
    }

    [Fact]
    public void Project_OptionsForCentralPackagesImplicitUsingsAndProperties()
    {
        var assembly = CodeAssembly.Create("Opts").HasReference(new CodePackageReference("Acme.Models", "1.2.3"));
        var options = new CodeGenerationOptions
        {
            OmitPackageVersions = true,
            ImplicitUsings = false,
            PreReleaseLabel = "beta",
            ProjectProperties = { ["LangVersion"] = "latest" }
        };

        var (project, _) = Generate(assembly, options);

        Assert.Null(project.Descendants("PackageReference").Single().Attribute("Version"));
        Assert.Equal("disable", project.Descendants("ImplicitUsings").Single().Value);
        Assert.Equal("0.0.0-beta", project.Descendants("Version").Single().Value);
        Assert.Equal("latest", project.Descendants("LangVersion").Single().Value);
    }

    [Fact]
    public void FileName_ReplacesInvalidCharacters()
        => Assert.Equal("My_Project.csproj", CsprojGenerator.FileName(CodeAssembly.Create("My\"Project")));
}
