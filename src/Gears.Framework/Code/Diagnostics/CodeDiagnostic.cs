using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>How serious a <see cref="CodeDiagnostic"/> is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeDiagnosticSeverity>))]
public enum CodeDiagnosticSeverity
{
    /// <summary>Something worth knowing, e.g. the spec was migrated.</summary>
    Info,
    /// <summary>The spec works but probably isn't what was meant.</summary>
    Warning,
    /// <summary>The spec can't be turned into code.</summary>
    Error
}

/// <summary>
/// A problem found in a spec. <see cref="SpecPath"/> points at the element, so a UI can
/// highlight it.
/// </summary>
/// <param name="Id">A stable code from <see cref="CodeDiagnosticIds"/>, e.g. <c>TC1010</c>.</param>
/// <param name="Severity">How serious it is.</param>
/// <param name="Message">What is wrong, for people.</param>
/// <param name="SpecPath">The element, e.g. <c>Classes[0].Properties[2]</c>; <see langword="null"/> for the whole spec.</param>
public sealed record CodeDiagnostic(string Id, CodeDiagnosticSeverity Severity, string Message, string? SpecPath = null)
{
    /// <summary>The underlying tool's code, e.g. the compiler's <c>CS0246</c>, when the diagnostic wraps one.</summary>
    public string? SourceId { get; init; }

    /// <summary>The generated or developer file, relative to the output directory, for compiler diagnostics.</summary>
    public string? FilePath { get; init; }

    /// <summary>The 1-based line in <see cref="FilePath"/>.</summary>
    public int? Line { get; init; }

    /// <summary>The 1-based column in <see cref="FilePath"/>.</summary>
    public int? Column { get; init; }

    /// <summary>The step that reported it, from <see cref="Id"/>.</summary>
    public CodeDiagnosticStage Stage => CodeDiagnosticIds.StageOf(Id);

    /// <inheritdoc/>
    public override string ToString()
    {
        var where = SpecPath is null ? string.Empty : $" at {SpecPath}";
        var file = FilePath is null ? string.Empty : $" ({FilePath}({Line},{Column}))";
        var source = SourceId is null ? string.Empty : $" [{SourceId}]";
        return $"{Severity} {Id}{source}{where}: {Message}{file}";
    }
}

/// <summary>The step of the pipeline a <see cref="CodeDiagnostic"/> comes from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodeDiagnosticStage>))]
public enum CodeDiagnosticStage
{
    /// <summary>Reading and migrating the spec (<c>TC0xxx</c>).</summary>
    Load,
    /// <summary>Checking the spec (<c>TC1xxx</c>).</summary>
    Validate,
    /// <summary>Generating code and the project (<c>TC2000</c>-<c>TC2499</c>).</summary>
    Generate,
    /// <summary>Writing generated files to disk (<c>TC2500</c>-<c>TC2999</c>).</summary>
    Write,
    /// <summary>Resolving references to assembly files (<c>TC301x</c>).</summary>
    Resolve,
    /// <summary>Compiling (<c>TC3xxx</c>, except <c>TC301x</c>).</summary>
    Compile,
    /// <summary>Reading code back into a spec (<c>TC4xxx</c>, planned).</summary>
    Parse
}

/// <summary>One entry of the diagnostic catalog, <see cref="CodeDiagnosticIds.All"/>.</summary>
/// <param name="Id">The code, e.g. <c>TC1010</c>.</param>
/// <param name="Name">The <see cref="CodeDiagnosticIds"/> constant's name, e.g. <c>InvalidIdentifier</c>.</param>
/// <param name="Stage">The step that reports it.</param>
/// <param name="Title">What it means, in one sentence.</param>
public sealed record CodeDiagnosticDescriptor(string Id, string Name, CodeDiagnosticStage Stage, string Title);

/// <summary>
/// The diagnostic codes. The range tells the stage (see <see cref="CodeDiagnosticStage"/>):
/// <c>TC0xxx</c> load, <c>TC1xxx</c> validate, <c>TC20xx</c> generate, <c>TC25xx</c> write,
/// <c>TC3xxx</c> compile, except <c>TC301x</c> resolve, <c>TC4xxx</c> parse. <see cref="All"/> lists
/// every code with its meaning, for UIs and the table in <c>docs/gears-code-diagnostics.md</c>.
/// Codes are stable: never reuse or renumber one.
/// </summary>
public static class CodeDiagnosticIds
{
    /// <summary>A spec problem with no more specific code.</summary>
    public const string General = "TC1000";

    /// <summary>The JSON is malformed or doesn't match the spec shape.</summary>
    public const string InvalidJson = "TC0001";
    /// <summary>The spec was written in an older format and was migrated on load.</summary>
    public const string SpecMigrated = "TC0002";
    /// <summary>The spec was written by a newer version of Gears.Framework.</summary>
    public const string UnsupportedSpecVersion = "TC0003";
    /// <summary>The spec file doesn't exist or can't be read.</summary>
    public const string SpecFileUnreadable = "TC0004";

    /// <summary>The assembly name, root namespace or a type namespace isn't a valid namespace.</summary>
    public const string InvalidNamespace = "TC1001";
    /// <summary>There are no target frameworks, or one doesn't look like a framework moniker.</summary>
    public const string InvalidTargetFramework = "TC1002";
    /// <summary>A reference is missing its id, version, path or name.</summary>
    public const string InvalidReference = "TC1003";
    /// <summary>A name can't be turned into a C# identifier.</summary>
    public const string InvalidIdentifier = "TC1010";
    /// <summary>Two types generate the same name in the same namespace.</summary>
    public const string DuplicateTypeName = "TC1012";
    /// <summary>Two members of a type generate the same name.</summary>
    public const string DuplicateMemberName = "TC1013";
    /// <summary>A member generates the same name as its type, which C# doesn't allow.</summary>
    public const string MemberNameMatchesType = "TC1014";
    /// <summary>A type reference is incomplete or not valid C#.</summary>
    public const string InvalidTypeReference = "TC1020";
    /// <summary>A type has no namespace, isn't declared in the spec, and the spec imports nothing it could come from.</summary>
    public const string UnresolvedTypeReference = "TC1021";
    /// <summary>An attribute argument can't be written: missing name, bad literal, unparsable expression.</summary>
    public const string InvalidArgument = "TC1030";
    /// <summary>A type can't be used as an attribute.</summary>
    public const string InvalidAttributeType = "TC1031";
    /// <summary>A default value or initializer isn't a valid C# expression.</summary>
    public const string InvalidExpression = "TC1040";
    /// <summary>Class modifiers conflict, or a class with partial methods isn't partial.</summary>
    public const string InvalidModifiers = "TC1050";
    /// <summary>A method breaks the partial method rules.</summary>
    public const string InvalidMethod = "TC1051";
    /// <summary>A constructor parameter matches no property.</summary>
    public const string InvalidConstructor = "TC1052";
    /// <summary>An enum's underlying type isn't an integral type.</summary>
    public const string InvalidEnum = "TC1053";
    /// <summary>A setting that interfaces ignore (<c>Required</c>, <c>DefaultValue</c>) is set on an interface property.</summary>
    public const string IgnoredOnInterface = "TC1060";
    /// <summary>A required property has no set or init accessor.</summary>
    public const string RequiredWithoutSetter = "TC1061";

    /// <summary>Generation failed on a spec that validated. This is a Gears.Framework bug: the validator and generator disagree.</summary>
    public const string GenerationFailed = "TC2001";
    /// <summary>An assembly reference has no path, so the generated project can't resolve it.</summary>
    public const string UnresolvableProjectReference = "TC2002";

    /// <summary>A file at a generated path exists but wasn't generated by Gears.Framework, so it was left alone.</summary>
    public const string FileNotOwned = "TC2501";
    /// <summary>A generated file would be written outside the output directory.</summary>
    public const string PathOutsideOutput = "TC2502";
    /// <summary>A file couldn't be written or deleted (access denied, locked, disk full).</summary>
    public const string WriteFailed = "TC2503";

    /// <summary>The compiler reported an error. <see cref="CodeDiagnostic.SourceId"/> has its code (<c>CS0246</c>).</summary>
    public const string CompileError = "TC3001";
    /// <summary>The compiler reported a warning. <see cref="CodeDiagnostic.SourceId"/> has its code (<c>CS8618</c>).</summary>
    public const string CompileWarning = "TC3002";
    /// <summary>A reference couldn't be resolved to an assembly file.</summary>
    public const string UnresolvedReference = "TC3010";
    /// <summary>The target framework can't be compiled in memory (only <c>netX.Y</c> is supported).</summary>
    public const string UnsupportedTargetFramework = "TC3011";
    /// <summary>No targeting pack was found, so the runtime's own assemblies were used instead of reference assemblies.</summary>
    public const string FrameworkFromRuntime = "TC3012";
    /// <summary>A package version range or wildcard was resolved to the highest installed match.</summary>
    public const string PackageVersionResolved = "TC3013";

    /// <summary>The project file doesn't exist, can't be read or isn't valid XML.</summary>
    public const string ProjectUnreadable = "TC4001";
    /// <summary>A project property uses an MSBuild expression that can't be evaluated outside MSBuild, so it was kept as written.</summary>
    public const string UnevaluatedProperty = "TC4002";
    /// <summary>A package reference has no version, in the project or a <c>Directory.Packages.props</c>, so <c>*</c> was used.</summary>
    public const string PackageVersionMissing = "TC4003";
    /// <summary>No source file carries the generated-file marker, so every file was read as the spec.</summary>
    public const string NoGeneratedFiles = "TC4004";
    /// <summary>A source file can't be read, or has syntax errors (the parts that parse are still read).</summary>
    public const string SourceError = "TC4010";
    /// <summary>A type couldn't be resolved, so it was kept as written and the file's usings were added to the spec.</summary>
    public const string UnresolvedSourceType = "TC4011";
    /// <summary>A type can't be expressed in a spec (struct, record, delegate, generic or nested type) and was skipped.</summary>
    public const string UnsupportedType = "TC4020";
    /// <summary>A member can't be expressed in a spec (field, event, method body, non-public or static member, ...) and was skipped.</summary>
    public const string UnsupportedMember = "TC4021";
    /// <summary>A type isn't public; the generator makes every type public.</summary>
    public const string AccessibilityChanged = "TC4022";
    /// <summary>A name isn't in the casing the generator writes, so regenerating renames it (<c>first_name</c> becomes <c>FirstName</c>).</summary>
    public const string NameChanged = "TC4023";

    /// <summary>Every code, in order. A test keeps this in step with the constants and <c>docs/gears-code-diagnostics.md</c>.</summary>
    public static IReadOnlyList<CodeDiagnosticDescriptor> All { get; } =
    [
        new(InvalidJson, nameof(InvalidJson), CodeDiagnosticStage.Load, "The JSON is malformed or doesn't match the spec shape."),
        new(SpecMigrated, nameof(SpecMigrated), CodeDiagnosticStage.Load, "The spec was written in an older format and was migrated on load."),
        new(UnsupportedSpecVersion, nameof(UnsupportedSpecVersion), CodeDiagnosticStage.Load, "The spec was written by a newer version of Gears.Framework."),
        new(SpecFileUnreadable, nameof(SpecFileUnreadable), CodeDiagnosticStage.Load, "The spec file doesn't exist or can't be read."),
        new(General, nameof(General), CodeDiagnosticStage.Validate, "A spec problem with no more specific code."),
        new(InvalidNamespace, nameof(InvalidNamespace), CodeDiagnosticStage.Validate, "The assembly name, root namespace or a type namespace isn't a valid namespace."),
        new(InvalidTargetFramework, nameof(InvalidTargetFramework), CodeDiagnosticStage.Validate, "There are no target frameworks, or one doesn't look like a framework moniker."),
        new(InvalidReference, nameof(InvalidReference), CodeDiagnosticStage.Validate, "A reference is missing its id, version, path or name."),
        new(InvalidIdentifier, nameof(InvalidIdentifier), CodeDiagnosticStage.Validate, "A name can't be turned into a C# identifier."),
        new(DuplicateTypeName, nameof(DuplicateTypeName), CodeDiagnosticStage.Validate, "Two types generate the same name in the same namespace."),
        new(DuplicateMemberName, nameof(DuplicateMemberName), CodeDiagnosticStage.Validate, "Two members of a type generate the same name."),
        new(MemberNameMatchesType, nameof(MemberNameMatchesType), CodeDiagnosticStage.Validate, "A member generates the same name as its type, which C# doesn't allow."),
        new(InvalidTypeReference, nameof(InvalidTypeReference), CodeDiagnosticStage.Validate, "A type reference is incomplete or not valid C#."),
        new(UnresolvedTypeReference, nameof(UnresolvedTypeReference), CodeDiagnosticStage.Validate, "A type has no namespace, isn't declared in the spec, and the spec imports nothing it could come from."),
        new(InvalidArgument, nameof(InvalidArgument), CodeDiagnosticStage.Validate, "An attribute argument can't be written: missing name, bad literal, unparsable expression."),
        new(InvalidAttributeType, nameof(InvalidAttributeType), CodeDiagnosticStage.Validate, "A type can't be used as an attribute."),
        new(InvalidExpression, nameof(InvalidExpression), CodeDiagnosticStage.Validate, "A default value or initializer isn't a valid C# expression."),
        new(InvalidModifiers, nameof(InvalidModifiers), CodeDiagnosticStage.Validate, "Class modifiers conflict, or a class with partial methods isn't partial."),
        new(InvalidMethod, nameof(InvalidMethod), CodeDiagnosticStage.Validate, "A method breaks the partial method rules."),
        new(InvalidConstructor, nameof(InvalidConstructor), CodeDiagnosticStage.Validate, "A constructor parameter matches no property and isn't passed to the initializer."),
        new(InvalidEnum, nameof(InvalidEnum), CodeDiagnosticStage.Validate, "An enum's underlying type isn't an integral type."),
        new(IgnoredOnInterface, nameof(IgnoredOnInterface), CodeDiagnosticStage.Validate, "A setting that interfaces ignore (Required, DefaultValue) is set on an interface property."),
        new(RequiredWithoutSetter, nameof(RequiredWithoutSetter), CodeDiagnosticStage.Validate, "A required property has no set or init accessor."),
        new(GenerationFailed, nameof(GenerationFailed), CodeDiagnosticStage.Generate, "Generation failed on a spec that validated: a Gears.Framework bug."),
        new(UnresolvableProjectReference, nameof(UnresolvableProjectReference), CodeDiagnosticStage.Generate, "An assembly reference has no path, so the generated project can't resolve it."),
        new(FileNotOwned, nameof(FileNotOwned), CodeDiagnosticStage.Write, "A file at a generated path exists but wasn't generated by Gears.Framework, so it was left alone."),
        new(PathOutsideOutput, nameof(PathOutsideOutput), CodeDiagnosticStage.Write, "A generated file would be written outside the output directory."),
        new(WriteFailed, nameof(WriteFailed), CodeDiagnosticStage.Write, "A file couldn't be written or deleted (access denied, locked, disk full)."),
        new(CompileError, nameof(CompileError), CodeDiagnosticStage.Compile, "The compiler reported an error; SourceId has its code (CS0246)."),
        new(CompileWarning, nameof(CompileWarning), CodeDiagnosticStage.Compile, "The compiler reported a warning; SourceId has its code (CS8618)."),
        new(UnresolvedReference, nameof(UnresolvedReference), CodeDiagnosticStage.Resolve, "A reference couldn't be resolved to an assembly file."),
        new(UnsupportedTargetFramework, nameof(UnsupportedTargetFramework), CodeDiagnosticStage.Resolve, "The target framework can't be compiled in memory (only netX.Y is supported)."),
        new(FrameworkFromRuntime, nameof(FrameworkFromRuntime), CodeDiagnosticStage.Resolve, "No targeting pack was found, so the runtime's own assemblies were used instead of reference assemblies."),
        new(PackageVersionResolved, nameof(PackageVersionResolved), CodeDiagnosticStage.Resolve, "A package version range or wildcard was resolved to the highest installed match."),
        new(ProjectUnreadable, nameof(ProjectUnreadable), CodeDiagnosticStage.Parse, "The project file doesn't exist, can't be read or isn't valid XML."),
        new(UnevaluatedProperty, nameof(UnevaluatedProperty), CodeDiagnosticStage.Parse, "A project property uses an MSBuild expression that can't be evaluated outside MSBuild, so it was kept as written."),
        new(PackageVersionMissing, nameof(PackageVersionMissing), CodeDiagnosticStage.Parse, "A package reference has no version, in the project or a Directory.Packages.props, so * was used."),
        new(NoGeneratedFiles, nameof(NoGeneratedFiles), CodeDiagnosticStage.Parse, "No source file carries the generated-file marker, so every file was read as the spec."),
        new(SourceError, nameof(SourceError), CodeDiagnosticStage.Parse, "A source file can't be read, or has syntax errors (the parts that parse are still read)."),
        new(UnresolvedSourceType, nameof(UnresolvedSourceType), CodeDiagnosticStage.Parse, "A type couldn't be resolved, so it was kept as written and the file's usings were added to the spec."),
        new(UnsupportedType, nameof(UnsupportedType), CodeDiagnosticStage.Parse, "A type can't be expressed in a spec (struct, record, delegate, generic or nested type) and was skipped."),
        new(UnsupportedMember, nameof(UnsupportedMember), CodeDiagnosticStage.Parse, "A member can't be expressed in a spec (field, event, method body, non-public or static member, ...) and was skipped."),
        new(AccessibilityChanged, nameof(AccessibilityChanged), CodeDiagnosticStage.Parse, "A type isn't public; the generator makes every type public."),
        new(NameChanged, nameof(NameChanged), CodeDiagnosticStage.Parse, "A name isn't in the casing the generator writes, so regenerating renames it (first_name becomes FirstName).")
    ];

    private static readonly Dictionary<string, CodeDiagnosticDescriptor> ById = All.ToDictionary(d => d.Id);

    /// <summary>The catalog entry for <paramref name="id"/>, or <see langword="null"/> for an unknown code.</summary>
    public static CodeDiagnosticDescriptor? Describe(string id) => ById.GetValueOrDefault(id);

    /// <summary>The stage of <paramref name="id"/>: from the catalog, else from its range.</summary>
    public static CodeDiagnosticStage StageOf(string id)
        => ById.TryGetValue(id, out var descriptor) ? descriptor.Stage : StageFromRange(id);

    /// <summary>The stage the range of <paramref name="id"/> stands for. Unknown shapes count as validation.</summary>
    internal static CodeDiagnosticStage StageFromRange(string id)
    {
        if (id.Length != 6 || !id.StartsWith("TC", StringComparison.Ordinal) || !int.TryParse(id.AsSpan(2), out var number))
            return CodeDiagnosticStage.Validate;
        return number switch
        {
            < 1000 => CodeDiagnosticStage.Load,
            < 2000 => CodeDiagnosticStage.Validate,
            < 2500 => CodeDiagnosticStage.Generate,
            < 3000 => CodeDiagnosticStage.Write,
            < 3010 => CodeDiagnosticStage.Compile,
            < 3020 => CodeDiagnosticStage.Resolve,
            < 4000 => CodeDiagnosticStage.Compile,
            _ => CodeDiagnosticStage.Parse
        };
    }
}
