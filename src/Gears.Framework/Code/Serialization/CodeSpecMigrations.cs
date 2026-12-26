using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gears.Code;

/// <summary>
/// Upgrades spec JSON from older <see cref="CodeAssembly.SpecVersion"/>s, one version at a
/// time, before it is deserialized. To change the format: bump
/// <see cref="CodeAssembly.CurrentSpecVersion"/> and append a step here that rewrites the
/// previous version's JSON into the new shape.
/// </summary>
internal static class CodeSpecMigrations
{
    private static readonly Action<JsonObject>[] Steps = [V0ToV1];

    /// <summary>The spec's version. Specs written before versioning (no <c>SpecVersion</c>) are version 0.</summary>
    /// <exception cref="InvalidOperationException">SpecVersion isn't a number.</exception>
    /// <exception cref="FormatException">SpecVersion isn't a number.</exception>
    internal static int ReadVersion(JsonObject root)
        => root["SpecVersion"] is JsonNode version ? version.GetValue<int>() : 0;

    /// <summary>Rewrites <paramref name="root"/> from <paramref name="fromVersion"/> to the current version, in place.</summary>
    internal static void Migrate(JsonObject root, int fromVersion)
    {
        for (var version = Math.Max(fromVersion, 0); version < CodeAssembly.CurrentSpecVersion; version++)
            Steps[version](root);
        root["SpecVersion"] = CodeAssembly.CurrentSpecVersion;
    }

    #region Version 0 → 1
    /// <summary>
    /// Version 0 is the format before <see cref="CodeTypeRef"/>: types were strings with
    /// <c>QuantityType</c> and <c>Nullable</c> beside them, elements carried <c>Assembly</c>
    /// and <c>Class</c> back-references, classes had a <c>BaseTypes</c> string list, and methods
    /// had delegate strings and a <c>ReturnParameter</c>.
    /// </summary>
    private static void V0ToV1(JsonObject root)
    {
        foreach (var attribute in Objects(root["Attributes"]))
            MigrateAttribute(attribute);

        foreach (var codeClass in Objects(root["Classes"]))
        {
            Remove(codeClass, "Assembly");
            MigrateBaseTypes(codeClass);
            foreach (var attribute in Objects(codeClass["Attributes"]))
                MigrateAttribute(attribute);
            foreach (var property in Objects(codeClass["Properties"]))
                MigrateTyped(property);
            foreach (var constructor in Objects(codeClass["Constructors"]))
            {
                Remove(constructor, "Assembly", "Class");
                foreach (var parameter in Objects(constructor["Parameters"]))
                    MigrateParameter(parameter);
            }
            foreach (var method in Objects(codeClass["Methods"]))
                MigrateMethod(method);
        }
    }

    /// <summary>
    /// <c>BaseTypes</c> didn't say which entry was the class. Names shaped like interfaces
    /// (<c>IPerson</c>) become base interfaces; the first other name becomes the base class.
    /// </summary>
    private static void MigrateBaseTypes(JsonObject codeClass)
    {
        if (codeClass["BaseTypes"] is not JsonArray baseTypes)
            return;

        var interfaces = codeClass["BaseInterfaces"] as JsonArray ?? [];
        foreach (var name in baseTypes.Select(StringValue).OfType<string>())
        {
            var looksLikeInterface = name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]);
            if (!looksLikeInterface && codeClass["BaseClass"] is null)
                codeClass["BaseClass"] = TypeNode(name, nullable: false, quantity: null);
            else
                interfaces.Add(TypeNode(name, nullable: false, quantity: null));
        }
        Remove(codeClass, "BaseTypes", "BaseInterfaces");
        if (interfaces.Count > 0)
            codeClass["BaseInterfaces"] = interfaces;
    }

    private static void MigrateMethod(JsonObject method)
    {
        Remove(method, "Assembly", "Class", "DelegateType", "DelegateString");
        if (method["ReturnParameter"] is JsonObject returnParameter)
        {
            MigrateTyped(returnParameter);
            method["ReturnType"] = returnParameter["Type"]?.DeepClone();
            // A method that returns a value can't be an optional hook.
            method["RequiresImplementation"] = true;
        }
        Remove(method, "ReturnParameter");
        foreach (var parameter in Objects(method["Parameters"]))
            MigrateParameter(parameter);
        foreach (var attribute in Objects(method["Attributes"]))
            MigrateAttribute(attribute);
    }

    private static void MigrateParameter(JsonObject parameter)
    {
        MigrateTyped(parameter);
        Remove(parameter, "Usage");
    }

    /// <summary>A property or parameter: string type plus Nullable and QuantityType become a <see cref="CodeTypeRef"/>.</summary>
    private static void MigrateTyped(JsonObject element)
    {
        if (StringValue(element["Type"]) is string typeName)
            element["Type"] = TypeNode(typeName, BoolValue(element["Nullable"]), StringValue(element["QuantityType"]));
        Remove(element, "Nullable", "QuantityType", "Assembly", "Class");
        foreach (var attribute in Objects(element["Attributes"]))
            MigrateAttribute(attribute);
    }

    private static void MigrateAttribute(JsonObject attribute)
    {
        if (StringValue(attribute["Type"]) is string typeName)
            attribute["Type"] = TypeNode(typeName, nullable: false, quantity: null);
        Remove(attribute, "Nullable", "QuantityType", "Assembly", "Attributes");

        foreach (var argument in Objects(attribute["Arguments"]))
        {
            if (StringValue(argument["Type"]) is string argumentType)
                argument["Type"] = TypeNode(argumentType, nullable: false, quantity: null);
            Remove(argument, "Nullable", "QuantityType", "Assembly", "Attributes");
            if (argument["Value"] is null)
                argument["Kind"] = nameof(CodeArgumentKind.Null);
        }
    }

    /// <summary>
    /// A type string as a <see cref="CodeTypeRef"/> node. A string that doesn't parse is kept,
    /// so deserializing reports it at its JSON path.
    /// </summary>
    private static JsonNode? TypeNode(string typeName, bool nullable, string? quantity)
    {
        if (!CodeTypeRef.TryParse(typeName, out var type))
            return JsonValue.Create(typeName);
        if (nullable)
            type.Nullable = true;
        type = quantity switch
        {
            "Array" => CodeTypeRef.ArrayOf(type),
            "NullableArray" => WithNullable(CodeTypeRef.ArrayOf(type)),
            "List" => CodeTypeRef.ListOf(type),
            "NullableList" => WithNullable(CodeTypeRef.ListOf(type)),
            _ => type
        };
        return JsonSerializer.SerializeToNode(type, CodeSpecJson.Options.GetTypeInfo(typeof(CodeTypeRef)));
    }

    private static CodeTypeRef WithNullable(CodeTypeRef type)
    {
        type.Nullable = true;
        return type;
    }
    #endregion

    #region JSON helpers
    private static IEnumerable<JsonObject> Objects(JsonNode? array)
        => array is JsonArray items ? items.OfType<JsonObject>().ToList() : [];

    private static void Remove(JsonObject element, params string[] names)
    {
        foreach (var name in names)
            element.Remove(name);
    }

    private static string? StringValue(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool BoolValue(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
    #endregion
}
