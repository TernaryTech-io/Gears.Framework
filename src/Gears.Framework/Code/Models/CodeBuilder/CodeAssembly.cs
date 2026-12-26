using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// The root of a spec: one generated project with its interfaces, classes and enums.
/// </summary>
public class CodeAssembly : ICodeAssembly
{
    /// <summary>The spec format version this library writes.</summary>
    public const int CurrentSpecVersion = 1;

    /// <summary>The spec format version. Older versions are migrated on load (Phase 2).</summary>
    [JsonPropertyOrder(-20)]
    public int SpecVersion { get; set; } = CurrentSpecVersion;

    /// <summary>The project name, also the default root namespace and assembly name.</summary>
    [JsonPropertyOrder(-19)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The namespace types are generated in when they don't set one. Defaults to <see cref="Name"/>.</summary>
    [JsonPropertyOrder(-18)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RootNamespace { get; set; }

    /// <summary>Major version.</summary>
    [JsonPropertyOrder(-17)]
    public long Major { get; set; }

    /// <summary>Minor version.</summary>
    [JsonPropertyOrder(-16)]
    public long Minor { get; set; }

    /// <summary>Patch version.</summary>
    [JsonPropertyOrder(-15)]
    public long Patch { get; set; }

    /// <summary>Whether this version is released. Unreleased versions get a pre-release suffix in the generated project.</summary>
    [JsonPropertyOrder(-14)]
    public bool Released { get; set; }

    /// <summary>The target frameworks of the generated project.</summary>
    [JsonPropertyOrder(-13)]
    public List<string> TargetFrameworks { get; set; } = ["net10.0"];

    /// <summary>
    /// Extra namespaces to import. Namespaces of every referenced type are imported automatically.
    /// </summary>
    [JsonPropertyOrder(-12)]
    public List<string> Usings { get; set; } = [];

    /// <summary>
    /// What the generated code depends on. Prefer assembly references by name only, so specs
    /// stay portable between machines.
    /// </summary>
    [JsonPropertyOrder(-11)]
    public List<CodeReference> References { get; set; } = [];

    /// <summary>
    /// An attribute that records where a property came from, taking the source name as its
    /// first constructor argument (e.g. a column-mapping attribute such as
    /// <c>ColumnAttribute(string name)</c>). When set, every class property whose
    /// <see cref="CodeProperty.SourceName"/> (or <see cref="CodeProperty.Name"/>) differs from its
    /// generated identifier gets <c>[Attribute("source name")]</c>, unless it already has one
    /// of that type. <c>first_name</c> becomes <c>[Column("first_name")] FirstName</c>.
    /// </summary>
    [JsonPropertyOrder(-10)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? SourceNameAttribute { get; set; }

    /// <summary>The interfaces.</summary>
    [JsonPropertyOrder(0)]
    public List<CodeInterface> Interfaces { get; set; } = [];

    /// <summary>The classes.</summary>
    [JsonPropertyOrder(1)]
    public List<CodeClass> Classes { get; set; } = [];

    /// <summary>The enums.</summary>
    [JsonPropertyOrder(2)]
    public List<CodeEnum> Enums { get; set; } = [];

    /// <summary>Assembly-level attributes (<c>[assembly: ...]</c>).</summary>
    [JsonPropertyOrder(90)]
    public List<CodeAttribute> Attributes { get; set; } = [];

    IEnumerable<string> ICodeAssembly.TargetFrameworks => TargetFrameworks;
    IEnumerable<string> ICodeAssembly.Usings => Usings;
    IEnumerable<CodeReference> ICodeAssembly.References => References;
    IEnumerable<ICodeInterface> ICodeAssembly.Interfaces => Interfaces;
    IEnumerable<ICodeClass> ICodeAssembly.Classes => Classes;
    IEnumerable<ICodeEnum> ICodeAssembly.Enums => Enums;
    IEnumerable<ICodeAttribute> ICodeEntity.Attributes => Attributes;

    /// <summary>Creates an assembly named <paramref name="name"/>.</summary>
    public static CodeAssembly Create(string name)
        => Create(assembly => assembly.Name = name);

    /// <summary>Creates and configures an assembly.</summary>
    public static CodeAssembly Create(Action<CodeAssembly> assemblyAction)
    {
        var assembly = new CodeAssembly();
        assemblyAction(assembly);
        return assembly;
    }

    /// <summary>Checks the spec. See <see cref="SpecValidator"/>.</summary>
    public CodeResult Validate() => SpecValidator.Validate(this);

    /// <summary>A normalized copy of the spec. See <see cref="CodeSpecNormalizer"/>.</summary>
    public CodeAssembly Normalize() => CodeSpecNormalizer.Normalize(this);

    /// <summary>The spec as JSON. See <see cref="CodeSpecJson"/>.</summary>
    public string ToJson() => CodeSpecJson.Serialize(this);

    /// <summary>The namespace types are generated in by default.</summary>
    public string GetRootNamespace()
        => string.IsNullOrWhiteSpace(RootNamespace) ? Name : RootNamespace;

    /// <summary>Every type the spec declares.</summary>
    public IEnumerable<CodeTypeDefinition> GetTypeDefinitions()
        => Interfaces.Cast<CodeTypeDefinition>().Concat(Classes).Concat(Enums);

    /// <summary>
    /// Sets the parent pointers that aren't serialized (<c>Assembly</c>, <c>DeclaringType</c>)
    /// throughout the spec. Call after deserializing or after editing lists directly.
    /// </summary>
    /// <returns>This assembly.</returns>
    public CodeAssembly Link()
    {
        foreach (var type in GetTypeDefinitions())
            type.Assembly = this;

        foreach (var type in Interfaces.Cast<CodeStructuredType>().Concat(Classes))
        {
            foreach (var property in type.Properties)
            {
                property.Assembly = this;
                property.DeclaringType = type;
            }
        }

        foreach (var codeClass in Classes)
        {
            foreach (var constructor in codeClass.Constructors)
            {
                constructor.Assembly = this;
                constructor.DeclaringType = codeClass;
                constructor.Parameters.ForEach(p => p.Assembly = this);
            }
            foreach (var method in codeClass.Methods)
            {
                method.Assembly = this;
                method.DeclaringType = codeClass;
                method.Parameters.ForEach(p => p.Assembly = this);
            }
        }

        foreach (var member in Enums.SelectMany(e => e.Members))
            member.Assembly = this;
        return this;
    }

    /// <summary>
    /// Adds a reference unless an equal one exists. Assembly references match by name.
    /// </summary>
    /// <returns>This assembly.</returns>
    public CodeAssembly AddReference(CodeReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var exists = reference is CodeAssemblyReference assemblyReference
            ? References.OfType<CodeAssemblyReference>().Any(r => string.Equals(r.Name, assemblyReference.Name, StringComparison.OrdinalIgnoreCase))
            : References.Contains(reference);
        if (!exists)
            References.Add(reference);
        return this;
    }

    /// <summary>
    /// Adds an assembly reference for every type that was added through the fluent API from a
    /// CLR type outside the .NET runtime (e.g. an attribute from another library).
    /// </summary>
    /// <returns>This assembly.</returns>
    public CodeAssembly AddReferencesFromTypes()
    {
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var types = GetTypeReferences()
            .Select(t => t.RuntimeType)
            .OfType<Type>()
            .Select(t => t.IsArray ? t.GetElementType()! : t)
            .Distinct();
        foreach (var type in types)
        {
            var location = type.Assembly.Location;
            if (string.IsNullOrEmpty(location)
                || string.Equals(Path.GetDirectoryName(location), runtimeDirectory, StringComparison.OrdinalIgnoreCase))
                continue;
            AddReference(CodeReference.ToAssemblyOf(type));
        }
        return this;
    }

    /// <summary>
    /// Every type reference in the spec, including type arguments, array elements, base types,
    /// attribute types and <c>typeof</c> arguments.
    /// </summary>
    public IEnumerable<CodeTypeRef> GetTypeReferences()
    {
        IEnumerable<CodeTypeRef> direct = FromAttributes(Attributes);
        if (SourceNameAttribute is not null)
            direct = direct.Append(SourceNameAttribute);
        return direct.SelectMany(t => t.SelfAndDescendants())
            .Concat(GetTypeDefinitions().SelectMany(GetTypeReferences));
    }

    /// <summary>
    /// The type references one declared type uses (its members, base types and attributes),
    /// including type arguments and array elements. <see cref="SourceNameAttribute"/> isn't
    /// included, since whether a class uses it depends on its property names.
    /// </summary>
    public IEnumerable<CodeTypeRef> GetTypeReferences(CodeTypeDefinition type)
        => DirectTypeReferences(type).SelectMany(t => t.SelfAndDescendants());

    /// <summary>The type references of the assembly-level attributes.</summary>
    public IEnumerable<CodeTypeRef> GetAssemblyAttributeTypeReferences()
        => FromAttributes(Attributes).SelectMany(t => t.SelfAndDescendants());

    private static IEnumerable<CodeTypeRef> FromAttributes(IEnumerable<CodeAttribute> attributes)
        => attributes.SelectMany(a => a.Arguments.SelectMany(FromArgument).Prepend(a.Type));

    private static IEnumerable<CodeTypeRef> FromArgument(CodeArgument argument)
    {
        if (argument.Type is not null)
            yield return argument.Type;
        if (argument.Kind == CodeArgumentKind.TypeOf && CodeTypeRef.TryParse(argument.Value, out var typeOf))
            yield return typeOf;
        foreach (var item in (argument.Items ?? []).SelectMany(FromArgument))
            yield return item;
    }

    private static IEnumerable<CodeTypeRef> FromParameters(IEnumerable<CodeParameter> parameters)
        => parameters.SelectMany(p => FromAttributes(p.Attributes).Prepend(p.Type));

    private IEnumerable<CodeTypeRef> DirectTypeReferences(CodeTypeDefinition type)
    {
        foreach (var t in FromAttributes(type.Attributes))
            yield return t;

        if (type is CodeStructuredType structured)
        {
            foreach (var t in structured.BaseInterfaces)
                yield return t;
            foreach (var property in structured.Properties)
            {
                yield return property.Type;
                foreach (var t in FromAttributes(property.Attributes))
                    yield return t;
            }
        }

        if (type is CodeClass codeClass)
        {
            if (codeClass.BaseClass is not null)
                yield return codeClass.BaseClass;
            foreach (var constructor in codeClass.Constructors)
                foreach (var t in FromParameters(constructor.Parameters).Concat(FromAttributes(constructor.Attributes)))
                    yield return t;
            foreach (var method in codeClass.Methods)
            {
                yield return method.GetEffectiveReturnType();
                foreach (var t in FromParameters(method.Parameters).Concat(FromAttributes(method.Attributes)))
                    yield return t;
            }
        }

        if (type is CodeEnum codeEnum)
        {
            if (codeEnum.UnderlyingType is not null)
                yield return codeEnum.UnderlyingType;
            foreach (var t in codeEnum.Members.SelectMany(m => FromAttributes(m.Attributes)))
                yield return t;
        }
    }
}

/// <summary>The root of a spec.</summary>
public interface ICodeAssembly : ICodeEntity
{
    /// <summary>The spec format version.</summary>
    int SpecVersion { get; }

    /// <summary>The project name.</summary>
    string Name { get; }

    /// <summary>The root namespace, if set explicitly.</summary>
    string? RootNamespace { get; }

    /// <summary>Major version.</summary>
    long Major { get; }

    /// <summary>Minor version.</summary>
    long Minor { get; }

    /// <summary>Patch version.</summary>
    long Patch { get; }

    /// <summary>Whether the version is released.</summary>
    bool Released { get; }

    /// <summary>The target frameworks.</summary>
    IEnumerable<string> TargetFrameworks { get; }

    /// <summary>Extra namespaces to import.</summary>
    IEnumerable<string> Usings { get; }

    /// <summary>What the generated code depends on.</summary>
    IEnumerable<CodeReference> References { get; }

    /// <summary>The interfaces.</summary>
    IEnumerable<ICodeInterface> Interfaces { get; }

    /// <summary>The classes.</summary>
    IEnumerable<ICodeClass> Classes { get; }

    /// <summary>The enums.</summary>
    IEnumerable<ICodeEnum> Enums { get; }

    /// <summary>The root namespace types are generated in by default.</summary>
    string GetRootNamespace();
}
