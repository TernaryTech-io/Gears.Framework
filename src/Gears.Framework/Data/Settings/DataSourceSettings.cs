using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Gears.Data;

/// <summary>
/// Settings every data source needs: which provider, how to connect, how names are derived,
/// and basic performance limits. Bindable from configuration and serializable to JSON.
/// </summary>
public abstract class DataSourceSettings
{
    /// <summary>
    /// The provider the settings are for. Set automatically by the provider's
    /// <c>UseXDataSource</c> registration extension.
    /// </summary>
    [Display(GroupName = "Connection", Name = "Provider", Description = "The data source provider.")]
    [JsonPropertyOrder(-10)]
    public DataSourceProvider Provider { get; set; }

    /// <summary>
    /// The connection string (or, for file-based providers, a <c>key=value;</c> string naming the file).
    /// </summary>
    [Display(GroupName = "Connection", Name = "Connection string", Description = "How to connect to the data source.")]
    [JsonPropertyOrder(-9)]
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Build the model automatically from the record types' <c>Db*</c> attributes.
    /// </summary>
    [Display(GroupName = "Connection", Name = "Auto-configure", Description = "Build the model automatically from the record types' attributes.")]
    public bool AutoConfigure { get; set; } = true;

    /// <summary>
    /// The command timeout, in seconds.
    /// </summary>
    [Display(GroupName = "Performance", Name = "Execution timeout (s)", Description = "Command timeout in seconds.")]
    [Range(1, 3600)]
    public int ExecutionTimeout { get; set; } = 10;

    /// <summary>
    /// The number of times a failed operation is retried.
    /// </summary>
    [Display(GroupName = "Performance", Name = "Retry attempts", Description = "Times a failed operation is retried.")]
    [Range(0, 100)]
    public int RetryAttempts { get; set; } = 3;

    /// <summary>
    /// The maximum number of statements (or documents) sent in one batch.
    /// </summary>
    [Display(GroupName = "Performance", Name = "Max batch size", Description = "Maximum statements or documents sent in one batch.")]
    [Range(1, 100_000)]
    public int MaxBatchSize { get; set; } = 42;

    /// <summary>
    /// How table and column names are derived.
    /// </summary>
    [Display(GroupName = "Naming", Name = "Naming")]
    public NamingSettings Naming { get; set; } = new();

    /// <summary>
    /// How file content is chunked by providers without native file storage.
    /// </summary>
    [Display(GroupName = "File storage", Name = "File storage")]
    public FileStorageSettings FileStorage { get; set; } = new();

    /// <summary>
    /// Provider-specific settings not covered by the other properties (e.g. CSV parsing options).
    /// </summary>
    [Display(GroupName = "Advanced", Name = "Additional properties", Description = "Provider-specific key/value settings.")]
    public Dictionary<string, string> AdditionalProperties { get; set; } = [];

    /// <summary>
    /// Whether <see cref="Validate"/> reports no errors.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => Validate().All(r => r.Severity != SettingsSeverity.Error);

    /// <summary>
    /// Checks the settings for missing or inconsistent values.
    /// </summary>
    /// <returns>Every problem found; empty when the settings are fine.</returns>
    public virtual IReadOnlyList<SettingsValidationResult> Validate()
    {
        List<SettingsValidationResult> results = [];
        if (Provider.GetDataAssemblyType() == null)
            results.Add(new(SettingsSeverity.Error, nameof(Provider), $"'{Provider}' is not an implemented data source provider."));
        if (string.IsNullOrWhiteSpace(ConnectionString))
            results.Add(new(SettingsSeverity.Error, nameof(ConnectionString), "A connection string is required."));
        AddRangeError(results, nameof(ExecutionTimeout), ExecutionTimeout, 1, 3600);
        AddRangeError(results, nameof(RetryAttempts), RetryAttempts, 0, 100);
        AddRangeError(results, nameof(MaxBatchSize), MaxBatchSize, 1, 100_000);
        results.AddRange(FileStorage.Validate(nameof(FileStorage)));
        return results;
    }

    private static void AddRangeError(List<SettingsValidationResult> results, string property, int value, int min, int max)
    {
        if (value < min || value > max)
            results.Add(new(SettingsSeverity.Error, property, $"Must be between {min} and {max}; was {value}."));
    }
}
