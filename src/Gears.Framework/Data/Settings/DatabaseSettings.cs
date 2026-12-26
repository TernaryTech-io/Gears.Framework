using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gears.Data;

/// <summary>
/// Settings for a database-backed data source: everything in <see cref="DataSourceSettings"/>,
/// plus whether the database is new or existing, its schema, protection against destructive
/// builder operations, and migrations.
/// </summary>
public class DatabaseSettings : DataSourceSettings
{
    /// <summary>
    /// Whether the application creates the database, or connects to one that already exists.
    /// </summary>
    [Display(GroupName = "Connection", Name = "Mode", Description = "Build a new database, or connect to an existing one.")]
    [JsonPropertyOrder(-8)]
    public DataSourceMode Mode { get; set; } = DataSourceMode.NewDatabase;

    /// <summary>
    /// The database name, for providers that need it separately from the connection string (e.g. MongoDB).
    /// </summary>
    [Display(GroupName = "Connection", Name = "Database name", Description = "Database name, when not part of the connection string.")]
    [JsonPropertyOrder(-7)]
    public string? DatabaseName { get; set; }

    /// <summary>
    /// The schema tables are created in when a record type's <see cref="DbTableAttribute"/>
    /// doesn't name one. <see langword="null"/> uses the provider default (<c>dbo</c>, <c>public</c>).
    /// Ignored by providers without schemas.
    /// </summary>
    [Display(GroupName = "Naming", Name = "Schema", Description = "Default schema for tables. Leave empty for the provider default.")]
    [JsonPropertyOrder(-6)]
    public string? Schema { get; set; }

    /// <summary>
    /// Guards against destructive builder operations.
    /// </summary>
    [Display(GroupName = "Protection", Name = "Protection")]
    [JsonPropertyOrder(1)]
    public ProtectionSettings Protection { get; set; } = new();

    /// <summary>
    /// EF Core migration and script-export settings.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Migrations")]
    [JsonPropertyOrder(2)]
    public MigrationSettings Migrations { get; set; } = new();

    /// <summary>
    /// Whether builders may drop the database or a schema: only in
    /// <see cref="DataSourceMode.NewDatabase"/> mode without <see cref="ProtectionSettings.NeverDeleteDatabase"/>.
    /// </summary>
    [JsonIgnore]
    public bool AllowsDestructiveChanges => Mode == DataSourceMode.NewDatabase && !Protection.NeverDeleteDatabase;

    /// <summary>
    /// Whether <paramref name="schema"/> is listed in <see cref="ProtectionSettings.ProtectedSchemas"/> (case-insensitive).
    /// </summary>
    public bool IsProtectedSchema(string schema)
        => Protection.ProtectedSchemas.Contains(schema, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the schema for a table: <paramref name="explicitSchema"/> (from
    /// <see cref="DbTableAttribute.Schema"/>), else <see cref="Schema"/>, else the provider default.
    /// </summary>
    /// <returns>The schema, or <see langword="null"/> when the provider has no schemas.</returns>
    public string? ResolveSchema(string? explicitSchema = null)
    {
        if (!Provider.SupportsSchemas())
            return null;
        if (!string.IsNullOrWhiteSpace(explicitSchema))
            return explicitSchema;
        return !string.IsNullOrWhiteSpace(Schema) ? Schema : Provider.DefaultSchema();
    }

    /// <inheritdoc/>
    public override IReadOnlyList<SettingsValidationResult> Validate()
    {
        var results = base.Validate().ToList();
        if (Provider == DataSourceProvider.Cosmos && string.IsNullOrWhiteSpace(DatabaseName))
            results.Add(new(SettingsSeverity.Error, nameof(DatabaseName), "Azure Cosmos DB requires a database name."));
        if (Provider == DataSourceProvider.DuckDb && IsPrivateDuckDbMemory(ConnectionString))
            results.Add(new(SettingsSeverity.Error, nameof(ConnectionString),
                "A plain DuckDB ':memory:' database is private to each connection, and Gears.Data opens one per call, so it can't keep data between calls. Use 'Data Source=:memory:?cache=shared' (kept for the application's lifetime) or a file."));
        if (!Provider.SupportsSchemas())
        {
            if (!string.IsNullOrWhiteSpace(Schema))
                results.Add(new(SettingsSeverity.Warning, nameof(Schema), $"{Provider} doesn't support schemas; the schema is ignored."));
            if (Protection.ProtectedSchemas.Count > 0)
                results.Add(new(SettingsSeverity.Warning, $"{nameof(Protection)}.{nameof(ProtectionSettings.ProtectedSchemas)}", $"{Provider} doesn't support schemas; protected schemas are ignored."));
        }
        if (Migrations.Enabled && !Provider.SupportsMigrations())
            results.Add(new(SettingsSeverity.Warning, $"{nameof(Migrations)}.{nameof(MigrationSettings.Enabled)}", $"{Provider} doesn't support migrations; the setting is ignored."));
        if (Mode == DataSourceMode.ExistingDatabase && Migrations.Enabled)
            results.Add(new(SettingsSeverity.Info, $"{nameof(Migrations)}.{nameof(MigrationSettings.Enabled)}", "Migrations will be applied to the existing database."));
        if (Mode == DataSourceMode.NewDatabase && Protection.NeverDeleteDatabase)
            results.Add(new(SettingsSeverity.Info, $"{nameof(Protection)}.{nameof(ProtectionSettings.NeverDeleteDatabase)}", "The database won't be dropped, even though it's a new database."));
        return results;
    }

    /// <summary>
    /// Whether a DuckDB connection string's <c>Data Source</c> is a plain <c>:memory:</c> database
    /// (not the shared <c>:memory:?cache=shared</c>).
    /// </summary>
    private static bool IsPrivateDuckDbMemory(string? connectionString)
    {
        foreach (var part in (connectionString ?? "").Split(';'))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
                continue;
            var key = part[..separator].Trim();
            if (key.Equals("Data Source", StringComparison.OrdinalIgnoreCase) || key.Equals("DataSource", StringComparison.OrdinalIgnoreCase))
            {
                var value = part[(separator + 1)..].Trim();
                return value.StartsWith(":memory:", StringComparison.OrdinalIgnoreCase)
                    && !value.Equals(":memory:?cache=shared", StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    /// <summary>
    /// Serializes these settings to JSON.
    /// </summary>
    /// <param name="includeConnectionString">Include <see cref="DataSourceSettings.ConnectionString"/>; omit it when the JSON may be stored or shared.</param>
    public string ToJson(bool includeConnectionString = true)
    {
        var node = JsonSerializer.SerializeToNode(this, TernaryDataSettings.JsonOptions)!.AsObject();
        if (!includeConnectionString)
            node.Remove(nameof(ConnectionString));
        return node.ToJsonString(TernaryDataSettings.JsonOptions);
    }

    /// <summary>
    /// Deserializes settings written by <see cref="ToJson"/>.
    /// </summary>
    /// <exception cref="JsonException">The JSON is invalid.</exception>
    public static DatabaseSettings FromJson(string json)
        => JsonSerializer.Deserialize<DatabaseSettings>(json, TernaryDataSettings.JsonOptions)
            ?? throw new JsonException("The JSON did not contain database settings.");
}
