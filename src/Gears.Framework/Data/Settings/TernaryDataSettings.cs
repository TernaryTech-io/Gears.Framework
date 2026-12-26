using Microsoft.Extensions.Configuration;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Gears.Data;

/// <summary>
/// The root of Gears.Data configuration: a set of named data sources. Binds from the
/// <c>"TernaryData"</c> configuration section and round-trips to JSON, e.g.
/// <code>
/// {
///   "TernaryData": {
///     "DataSources": {
///       "Customers": { "Provider": "MsSql", "ConnectionString": "...", "Schema": "sales" }
///     }
///   }
/// }
/// </code>
/// </summary>
public class TernaryDataSettings
{
    /// <summary>The configuration section name: <c>"TernaryData"</c>.</summary>
    public const string SectionName = "TernaryData";

    /// <summary>
    /// The JSON options used for serialization: indented, enums as strings, nulls omitted.
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// The configured data sources, keyed by name.
    /// </summary>
    public Dictionary<string, DatabaseSettings> DataSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds (or replaces) a named data source.
    /// </summary>
    /// <returns>This instance, for chaining.</returns>
    public TernaryDataSettings Add(string name, DatabaseSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        DataSources[name] = settings;
        return this;
    }

    /// <summary>
    /// Gets a named data source (case-insensitive).
    /// </summary>
    /// <exception cref="KeyNotFoundException">No data source has that name.</exception>
    public DatabaseSettings Get(string name)
    {
        if (DataSources.TryGetValue(name, out var settings))
            return settings;
        var match = DataSources.FirstOrDefault(kvp => string.Equals(kvp.Key, name, StringComparison.OrdinalIgnoreCase));
        return match.Value ?? throw new KeyNotFoundException(
            $"No data source named '{name}' is configured. Configured: {string.Join(", ", DataSources.Keys)}.");
    }

    /// <summary>
    /// Validates every data source.
    /// </summary>
    /// <returns>The problems found, keyed by data source name; sources without problems are omitted.</returns>
    public IReadOnlyDictionary<string, IReadOnlyList<SettingsValidationResult>> Validate()
        => DataSources
            .Select(kvp => (kvp.Key, Results: kvp.Value.Validate()))
            .Where(x => x.Results.Count > 0)
            .ToDictionary(x => x.Key, x => x.Results);

    #region JSON
    /// <summary>
    /// Serializes the settings as an appsettings-style fragment wrapped in the
    /// <c>"TernaryData"</c> section.
    /// </summary>
    /// <param name="includeConnectionStrings">Include connection strings; omit them when the JSON may be stored or shared.</param>
    public string ToJson(bool includeConnectionStrings = true)
        => ToSectionNode(includeConnectionStrings).ToJsonString(JsonOptions);

    /// <summary>
    /// Deserializes settings, accepting either the wrapped form written by <see cref="ToJson"/>
    /// (or a whole appsettings.json file) or the bare <c>{ "DataSources": { ... } }</c> object.
    /// </summary>
    /// <exception cref="JsonException">The JSON is invalid.</exception>
    public static TernaryDataSettings FromJson(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject()
            ?? throw new JsonException("The JSON did not contain Gears.Data settings.");
        var section = root.TryGetPropertyValue(SectionName, out var wrapped) && wrapped is JsonObject obj ? obj : root;
        var settings = section.Deserialize<TernaryDataSettings>(JsonOptions) ?? new();
        // Re-key with the case-insensitive comparer deserialization doesn't preserve.
        settings.DataSources = new(settings.DataSources, StringComparer.OrdinalIgnoreCase);
        return settings;
    }

    /// <summary>
    /// Writes the settings to a JSON file. If the file already holds a JSON object (such as
    /// appsettings.json), only its <c>"TernaryData"</c> section is replaced and everything else is kept.
    /// </summary>
    /// <param name="path">The file to write.</param>
    /// <param name="includeConnectionStrings">Include connection strings.</param>
    public void WriteToFile(string path, bool includeConnectionStrings = true)
    {
        JsonObject root = [];
        if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject existing)
            root = existing;
        root[SectionName] = ToSectionNode(includeConnectionStrings)[SectionName]!.DeepClone();
        File.WriteAllText(path, root.ToJsonString(JsonOptions));
    }

    /// <summary>
    /// Reads settings from a JSON file written by <see cref="WriteToFile"/> (or any appsettings.json).
    /// </summary>
    public static TernaryDataSettings FromFile(string path)
        => FromJson(File.ReadAllText(path));

    private JsonObject ToSectionNode(bool includeConnectionStrings)
    {
        var settings = JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();
        if (!includeConnectionStrings && settings[nameof(DataSources)] is JsonObject sources)
        {
            foreach (var (_, source) in sources)
                (source as JsonObject)?.Remove(nameof(DataSourceSettings.ConnectionString));
        }
        return new JsonObject { [SectionName] = settings };
    }
    #endregion

    /// <summary>
    /// Binds settings from configuration. Accepts either the configuration root (the
    /// <c>"TernaryData"</c> section is used) or the section itself.
    /// </summary>
    public static TernaryDataSettings FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        IConfiguration source = section.Exists() ? section : configuration;
        var settings = new TernaryDataSettings();
        source.Bind(settings);
        return settings;
    }
}
