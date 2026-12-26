using Gears.Data.Types;

namespace Gears.Data;

/// <summary>
/// Fluent helpers for configuring settings in code. Each returns the settings it was called on.
/// </summary>
public static class DatabaseSettingsExtensions
{
    /// <summary>
    /// Sets the connection string and, optionally, the database name.
    /// </summary>
    public static DatabaseSettings UseConnection(this DatabaseSettings settings, string connectionString, string? databaseName = null)
    {
        settings.ConnectionString = connectionString;
        if (databaseName != null)
            settings.DatabaseName = databaseName;
        return settings;
    }

    /// <summary>
    /// Marks the database as one the application builds and owns (<see cref="DataSourceMode.NewDatabase"/>).
    /// </summary>
    public static DatabaseSettings UseNewDatabase(this DatabaseSettings settings)
    {
        settings.Mode = DataSourceMode.NewDatabase;
        return settings;
    }

    /// <summary>
    /// Marks the database as pre-existing (<see cref="DataSourceMode.ExistingDatabase"/>): builders
    /// never drop it, and the given schemas are protected.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="protectedSchemas">Schemas the builder must never touch.</param>
    public static DatabaseSettings UseExistingDatabase(this DatabaseSettings settings, params string[] protectedSchemas)
    {
        settings.Mode = DataSourceMode.ExistingDatabase;
        settings.Protection.NeverDeleteDatabase = true;
        foreach (var schema in protectedSchemas)
        {
            if (!settings.IsProtectedSchema(schema))
                settings.Protection.ProtectedSchemas.Add(schema);
        }
        return settings;
    }

    /// <summary>
    /// Sets the default schema for tables.
    /// </summary>
    public static DatabaseSettings UseSchema(this DatabaseSettings settings, string schema)
    {
        settings.Schema = schema;
        return settings;
    }

    /// <summary>
    /// Sets the casing for derived table and column names.
    /// </summary>
    public static TSettings UseCasing<TSettings>(this TSettings settings, CasingOption table = CasingOption.None, CasingOption column = CasingOption.None)
        where TSettings : DataSourceSettings
    {
        settings.Naming.TableCasing = table;
        settings.Naming.ColumnCasing = column;
        return settings;
    }

    /// <summary>
    /// Enables EF Core migrations, optionally setting the migrations assembly and folder.
    /// </summary>
    public static DatabaseSettings UseMigrations(this DatabaseSettings settings, string? assembly = null, string? folder = null)
    {
        settings.Migrations.Enabled = true;
        if (assembly != null)
            settings.Migrations.Assembly = assembly;
        if (folder != null)
            settings.Migrations.Folder = folder;
        return settings;
    }

    /// <summary>
    /// Sets the command timeout (seconds) and retry count.
    /// </summary>
    public static TSettings WithTimeouts<TSettings>(this TSettings settings, int executionTimeout, int retryAttempts)
        where TSettings : DataSourceSettings
    {
        settings.ExecutionTimeout = executionTimeout;
        settings.RetryAttempts = retryAttempts;
        return settings;
    }

    /// <summary>
    /// Sets the maximum batch size.
    /// </summary>
    public static TSettings WithMaxBatchSize<TSettings>(this TSettings settings, int maxBatchSize)
        where TSettings : DataSourceSettings
    {
        settings.MaxBatchSize = maxBatchSize;
        return settings;
    }

    /// <summary>
    /// Adds a provider-specific setting to <see cref="DataSourceSettings.AdditionalProperties"/>.
    /// </summary>
    public static TSettings WithProperty<TSettings>(this TSettings settings, string key, string value)
        where TSettings : DataSourceSettings
    {
        settings.AdditionalProperties[key] = value;
        return settings;
    }
}
