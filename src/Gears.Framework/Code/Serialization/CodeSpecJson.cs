using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Gears.Code;

/// <summary>
/// Reads and writes specs as JSON. Always go through this class rather than calling
/// <see cref="JsonSerializer"/> directly. It uses the source-generated metadata, omits empty
/// lists and default values, accepts comments, trailing commas and any property-name casing,
/// migrates older spec versions, and links the result.
/// </summary>
public static class CodeSpecJson
{
    /// <summary>The serializer options for specs. Read-only.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonTypeInfo<CodeAssembly> AssemblyInfo => (JsonTypeInfo<CodeAssembly>)Options.GetTypeInfo(typeof(CodeAssembly));

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(CodeSpecJsonContext.Default.Options)
        {
            TypeInfoResolver = CodeSpecJsonContext.Default.WithAddedModifier(OmitEmptyCollections)
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>Empty lists are noise in a spec: skip them when writing. Reading leaves the list's default.</summary>
    private static void OmitEmptyCollections(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
            return;
        foreach (var property in typeInfo.Properties)
        {
            if (property.PropertyType == typeof(string) || !typeof(ICollection).IsAssignableFrom(property.PropertyType))
                continue;
            var existing = property.ShouldSerialize;
            property.ShouldSerialize = (owner, value) =>
                value is not ICollection { Count: 0 } && (existing?.Invoke(owner, value) ?? true);
        }
    }

    #region Writing
    /// <summary>The spec as indented JSON.</summary>
    public static string Serialize(CodeAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return JsonSerializer.Serialize(assembly, AssemblyInfo);
    }

    /// <summary>Writes the spec as JSON to <paramref name="stream"/>.</summary>
    public static void Serialize(CodeAssembly assembly, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        JsonSerializer.Serialize(stream, assembly, AssemblyInfo);
    }

    /// <summary>Writes the spec as JSON to a file, replacing it.</summary>
    public static void SaveFile(CodeAssembly assembly, string path)
    {
        using var stream = File.Create(path);
        Serialize(assembly, stream);
    }
    #endregion

    #region Reading
    /// <summary>
    /// Reads a spec. Older spec versions are migrated (with an info diagnostic), newer ones are
    /// rejected, and the result is linked. Malformed JSON is reported as
    /// <see cref="CodeDiagnosticIds.InvalidJson"/> with the JSON path, not thrown. The spec isn't
    /// validated; call <see cref="SpecValidator.Validate"/> for that.
    /// </summary>
    public static CodeResult<CodeAssembly> Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, NodeOptions, DocumentOptions);
        }
        catch (JsonException e)
        {
            return Failed(e);
        }
        return FromNode(node);
    }

    /// <summary>Reads a spec from <paramref name="stream"/>. See <see cref="Deserialize(string)"/>.</summary>
    public static CodeResult<CodeAssembly> Deserialize(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(stream, NodeOptions, DocumentOptions);
        }
        catch (JsonException e)
        {
            return Failed(e);
        }
        return FromNode(node);
    }

    /// <summary>
    /// Reads a spec from a file. See <see cref="Deserialize(string)"/>. A missing or unreadable
    /// file is a <see cref="CodeDiagnosticIds.SpecFileUnreadable"/> error.
    /// </summary>
    public static CodeResult<CodeAssembly> LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FileStream stream;
        try
        {
            stream = File.OpenRead(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(null, [new CodeDiagnostic(CodeDiagnosticIds.SpecFileUnreadable, CodeDiagnosticSeverity.Error,
                $"'{path}' can't be read: {e.Message}") { FilePath = path }]);
        }
        using (stream)
            return Deserialize(stream);
    }

    private static JsonNodeOptions NodeOptions => new() { PropertyNameCaseInsensitive = true };

    private static JsonDocumentOptions DocumentOptions => new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static CodeResult<CodeAssembly> FromNode(JsonNode? node)
    {
        if (node is not JsonObject root)
            return new(null, [new CodeDiagnostic(CodeDiagnosticIds.InvalidJson, CodeDiagnosticSeverity.Error, "A spec must be a JSON object.")]);

        List<CodeDiagnostic> diagnostics = [];
        int version;
        try
        {
            version = CodeSpecMigrations.ReadVersion(root);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return new(null, [new CodeDiagnostic(CodeDiagnosticIds.InvalidJson, CodeDiagnosticSeverity.Error, "SpecVersion must be a number.", "SpecVersion")]);
        }

        if (version > CodeAssembly.CurrentSpecVersion)
            return new(null, [new CodeDiagnostic(CodeDiagnosticIds.UnsupportedSpecVersion, CodeDiagnosticSeverity.Error,
                $"SpecVersion {version} was written by a newer Gears.Framework; this one reads up to {CodeAssembly.CurrentSpecVersion}.", "SpecVersion")]);

        if (version < CodeAssembly.CurrentSpecVersion)
        {
            CodeSpecMigrations.Migrate(root, version);
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.SpecMigrated, CodeDiagnosticSeverity.Info,
                $"The spec was migrated from SpecVersion {version} to {CodeAssembly.CurrentSpecVersion}. Save it to keep the new format."));
        }

        try
        {
            var assembly = root.Deserialize(AssemblyInfo)
                ?? throw new JsonException("The spec is empty.");
            return new(assembly.Link(), diagnostics);
        }
        catch (JsonException e)
        {
            return Failed(e, diagnostics);
        }
        catch (CodeSpecException e)
        {
            diagnostics.Add(new CodeDiagnostic(e.Id, CodeDiagnosticSeverity.Error, e.Message));
            return new(null, diagnostics);
        }
    }

    private static CodeResult<CodeAssembly> Failed(JsonException e, IEnumerable<CodeDiagnostic>? diagnostics = null)
    {
        var path = string.IsNullOrEmpty(e.Path) || e.Path == "$" ? null : e.Path.TrimStart('$', '.');
        var message = e.LineNumber is long line ? $"{e.Message} (line {line + 1})" : e.Message;
        return new(null, [.. diagnostics ?? [], new CodeDiagnostic(CodeDiagnosticIds.InvalidJson, CodeDiagnosticSeverity.Error, message, path)]);
    }
    #endregion

    #region Schema
    /// <summary>
    /// A JSON Schema for specs, so the app builder (or an editor) can validate input and drive
    /// forms. It describes the shape only; <see cref="SpecValidator"/> checks the meaning.
    /// </summary>
    public static JsonNode GetJsonSchema()
    {
        var schema = Options.GetJsonSchemaAsNode(typeof(CodeAssembly), new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true
        });
        if (schema is JsonObject root)
        {
            root.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
            root.Insert(1, "title", $"Gears.Framework spec (SpecVersion {CodeAssembly.CurrentSpecVersion})");
        }
        return schema;
    }
    #endregion
}

/// <summary>Source-generated serialization metadata for specs.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CodeAssembly))]
[JsonSerializable(typeof(CodeTypeRef))]
internal partial class CodeSpecJsonContext : JsonSerializerContext
{
}
