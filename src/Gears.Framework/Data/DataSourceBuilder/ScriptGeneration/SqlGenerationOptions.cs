namespace Gears.Data;

/// <summary>
/// Options for the attribute-driven SQL script generators (MsSqlScriptGenerator,
/// PgSqlScriptBuilder, SqliteScriptGenerator). Not part of the data source settings: the
/// generators are an early-development alternative to EF Core and take these per call.
/// </summary>
public record SqlGenerationOptions
{
    /// <summary>
    /// Overrides the table name. When not set, the <see cref="DbTableAttribute.Name"/> or type name is used.
    /// </summary>
    public string? TableName { get; set; }

    /// <summary>
    /// Overrides <see cref="DbTableAttribute.Schema"/>. When neither is set, falls back to "dbo" for SqlServer, "public" for Postgres.
    /// </summary>
    public string? SchemaName { get; set; }

    /// <summary>
    /// Emit a drop statement before each create.
    /// </summary>
    public bool DropIfExists { get; set; } = false;

    /// <summary>
    /// Emit explanatory comments in the generated script.
    /// </summary>
    public bool IncludeComments { get; set; } = true;

    /// <summary>
    /// Emit statements for indexes declared with <see cref="DbIndexAttribute"/>.
    /// </summary>
    public bool GenerateIndexes { get; set; } = true;

    /// <summary>
    /// When altering an existing table, allows dropping columns/indexes that are no longer
    /// on the record and altering changed column types in place. Defaults to true: this
    /// generator is meant for early development, where consumers are urged to move to
    /// EF Core migrations (<see cref="EFCoreDataSourceBuilder{TData}.CreateMigration()"/>)
    /// once they need to preserve data across schema changes.
    /// </summary>
    public bool AllowDestructiveChanges { get; set; } = true;
}
