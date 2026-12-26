using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// A data source builder for Entity Framework Core sources, adding migration management.
/// </summary>
public interface IEntityFrameworkDataSourceBuilder : IDataSourceBuilder
{
    /// <summary>Scaffolds a new migration for the data source into <see cref="MigrationSettings.Folder"/>, named after the data source.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult CreateMigration();

    /// <summary>
    /// Scaffolds a new migration named <paramref name="migrationName"/> into
    /// <see cref="MigrationSettings.Folder"/>. Names must be unique among the assembly's
    /// migrations, so callers that create one per change pass a fresh name each time.
    /// </summary>
    /// <param name="migrationName">The migration's class name (EF prefixes the file and id with a timestamp).</param>
    /// <returns><see cref="BuildResultStatus.NoChanges"/> when the model hasn't changed (nothing is written).</returns>
    BuildResult CreateMigration(string migrationName);

    /// <summary>Applies all pending migrations to the database.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult ApplyMigrations();

    /// <summary>Removes the most recent migration.</summary>
    /// <param name="migrationName">The name of the migration to remove.</param>
    /// <param name="force">Remove the migration even if it has been applied.</param>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult DeleteMigration(string migrationName, bool force = false);

    /// <summary>Lists known migrations, keyed by name, with a status of <c>"Pending"</c> or <c>"Applied"</c>.</summary>
    Dictionary<string, string> ListMigrations();

    /// <summary>Generates a SQL script for a range of migrations using <c>dotnet ef migrations script</c>.</summary>
    /// <param name="start">The migration to start from; <c>"0"</c> for the beginning.</param>
    /// <param name="end">The migration to end at; <see langword="null"/> for the latest.</param>
    /// <param name="idempotent">Generate a script that can be run against a database at any migration.</param>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult GenerateMigrationScript(string? start = "0", string? end = null, bool idempotent = false);
}

/// <summary>
/// Creates, updates and deletes the physical store (database, schema, tables) behind a
/// data source.
/// </summary>
public interface IDataSourceBuilder
{
    /// <summary>The data source's settings, including mode, schema, protection and migrations.</summary>
    DatabaseSettings Settings { get; }

    /// <summary>The factory used to open data source instances.</summary>
    IDataSourceFactory ProviderFactory { get; }

    /// <summary>The logger used by the builder.</summary>
    ILogger Logger { get; }

    /// <summary>Opens a new instance of the data source.</summary>
    IDataSource OpenDataSource();

    /// <summary>Tests whether the data source can be reached.</summary>
    bool TestConnection();

    /// <summary>Creates the database.</summary>
    /// <param name="dropIfExists">Drop the existing database first. Ignored unless <see cref="DatabaseSettings.AllowsDestructiveChanges"/>.</param>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult CreateDatabase(bool dropIfExists);

    /// <summary>Brings the database up to date with the model.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult UpdateDatabase();

    /// <summary>Deletes the database.</summary>
    /// <returns><see cref="BuildResultStatus.NoChanges"/> if there was nothing to delete.</returns>
    BuildResult DeleteDatabase();

    /// <summary>Creates the schema(s) used by the record types.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult CreateSchema();

    /// <summary>Creates the tables for the record types.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult CreateTables();

    /// <summary>Brings the tables up to date with the record types.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult UpdateTables();

    /// <summary>Deletes the tables for the record types.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult DeleteTables();

    /// <summary>Brings the schema(s) up to date with the record types.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult UpdateSchema();

    /// <summary>Deletes the schema(s) used by the record types, other than any in <see cref="ProtectionSettings.ProtectedSchemas"/>.</summary>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    BuildResult DeleteSchema();

    /// <summary>Generates a script that creates the store for the current model.</summary>
    string GenerateCreateScript();
}
