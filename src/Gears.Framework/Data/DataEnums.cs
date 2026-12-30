namespace Gears.Data;

/// <summary>
/// Identifies a kind of data source. Concrete providers are composed from the capability
/// flags they support (e.g. <see cref="MsSql"/> is <see cref="Relational"/> and
/// <see cref="EntityFramework"/>); the <see cref="GearsDataAssemblyAttribute"/> on each
/// concrete member names the assembly that implements it.
/// </summary>
[Flags]
public enum DataSourceProvider
{
    /// <summary>Tables behind an API, such as a spreadsheet's sheets (<see cref="Tables.ApiDataSource{TData, TRecord}"/>).</summary>
    [GearsDataAssembly("Gears.Framework")]
    Api = 0,
    /// <summary>A file-backed data source.</summary>
    File = 1,
    /// <summary>A database-backed data source.</summary>
    Database = 2,
    /// <summary>A database accessed through Entity Framework Core.</summary>
    EntityFramework = 4 | Database,
    /// <summary>A relational (SQL) database.</summary>
    Relational = 8,
    /// <summary>SQLite, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.Sqlite")]
    Sqlite = 16 | Relational | EntityFramework | File,
    /// <summary>Microsoft SQL Server, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.MsSql")]
    MsSql = 32 | Relational | EntityFramework,
    /// <summary>PostgreSQL, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.PgSql")]
    PgSql = 64 | Relational | EntityFramework,
    /// <summary>MariaDB, via Entity Framework Core. Not yet implemented.</summary>
    MariaDb = 128 | Relational | EntityFramework,
    /// <summary>MongoDB, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.MongoDb")]
    MongoDb = 256 | EntityFramework,
    /// <summary>LiteDB, an embedded document database.</summary>
    [GearsDataAssembly("Gears.Data.LiteDb")]
    LiteDb = 512 | Database | File,
    /// <summary>Supabase. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.Supabase")]
    Supabase = 1024 | Api | PgSql,
    /// <summary>Comma-separated value files.</summary>
    [GearsDataAssembly("Gears.Data.Csv")]
    Csv = 2048 | File,
    /// <summary>Spreadsheet files.</summary>
    [GearsDataAssembly("Gears.Data.Spreadsheet")]
    Spreadsheet = 4096 | File,
    /// <summary>MySql, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.MySql")]
    MySql = 8192 | Relational | EntityFramework,
    /// <summary>Oracle Database, via Entity Framework Core. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.Oracle")]
    Oracle = 32768 | Relational | EntityFramework,
    /// <summary>Firebird, via Entity Framework Core. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.Firebird")]
    Firebird = 65536 | Relational | EntityFramework,
    /// <summary>DuckDB, via Entity Framework Core. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.DuckDb")]
    DuckDb = 131072 | Relational | EntityFramework | File,
    /// <summary>Google Cloud Spanner, via Entity Framework Core. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.Spanner")]
    Spanner = 262144 | Relational | EntityFramework,
    /// <summary>Azure Cosmos DB for NoSQL, via Entity Framework Core.</summary>
    [GearsDataAssembly("Gears.Data.Cosmos")]
    Cosmos = 524288 | EntityFramework,
    /// <summary>Couchbase, via Entity Framework Core. Not yet implemented.</summary>
    [GearsDataAssembly("Gears.Data.Couchbase")]
    Couchbase = 1048576 | EntityFramework,
    /// <summary>Snowflake, via Entity Framework Core (<c>EFCore.Snowflake</c>).</summary>
    [GearsDataAssembly("Gears.Data.Snowflake")]
    Snowflake = 16384 | Relational | EntityFramework,
}

/// <summary>
/// What each <see cref="DataSourceProvider"/> supports, so settings validation and UIs can show
/// only the options that apply.
/// </summary>
public static class DataSourceProviderCapabilities
{
    /// <summary>
    /// Whether the provider organizes tables into schemas (SQL Server, PostgreSQL, Snowflake).
    /// </summary>
    public static bool SupportsSchemas(this DataSourceProvider provider)
        => provider is DataSourceProvider.MsSql or DataSourceProvider.PgSql
            or DataSourceProvider.Snowflake or DataSourceProvider.DuckDb;

    /// <summary>
    /// The schema the provider uses when none is configured: <c>dbo</c> for SQL Server,
    /// <c>public</c> for PostgreSQL, <c>PUBLIC</c> for Snowflake, <c>main</c> for DuckDB,
    /// otherwise <see langword="null"/>.
    /// </summary>
    public static string? DefaultSchema(this DataSourceProvider provider) => provider switch
    {
        DataSourceProvider.MsSql => "dbo",
        DataSourceProvider.PgSql => "public",
        DataSourceProvider.Snowflake => "PUBLIC",
        DataSourceProvider.DuckDb => "main",
        _ => null
    };

    /// <summary>
    /// Whether <see cref="DbIndexAttribute"/>s create indexes in the store. True for database
    /// providers, except Snowflake (whose permanent tables have no ordinary indexes) and Cosmos
    /// (whose secondary indexes cannot provide uniqueness); false for file providers.
    /// </summary>
    public static bool SupportsIndexes(this DataSourceProvider provider)
        => provider.HasFlag(DataSourceProvider.Database)
            && provider is not DataSourceProvider.Snowflake and not DataSourceProvider.Cosmos;

    /// <summary>
    /// Whether the provider supports EF Core migrations (the relational EF Core providers).
    /// </summary>
    public static bool SupportsMigrations(this DataSourceProvider provider)
        => provider.HasFlag(DataSourceProvider.Relational) && provider.HasFlag(DataSourceProvider.EntityFramework);

    /// <summary>
    /// Whether <c>DbHasOne</c>/<c>DbHasMany</c> relations between records work fully: loading
    /// related records (<c>Include</c>), inverse navigations and cascade delete. True for the
    /// relational EF Core providers; MongoDB has no joins.
    /// </summary>
    public static bool SupportsNavigations(this DataSourceProvider provider)
        => provider.HasFlag(DataSourceProvider.Relational) && provider.HasFlag(DataSourceProvider.EntityFramework);

    /// <summary>
    /// Whether a record can at least store references to other records: every provider that
    /// <see cref="SupportsNavigations"/>, plus LiteDB, which stores <c>DbRef</c>s (no
    /// <c>Include</c>, inverse maintenance or cascade delete).
    /// </summary>
    public static bool SupportsReferences(this DataSourceProvider provider)
        => provider.SupportsNavigations() || provider == DataSourceProvider.LiteDb;

    /// <summary>
    /// Whether the provider honors <see cref="DbColumnAttribute.Precision"/>/<see cref="DbColumnAttribute.Scale"/>
    /// and <see cref="DbDefaultValueAttribute"/> (the relational EF Core providers).
    /// </summary>
    public static bool SupportsColumnFacets(this DataSourceProvider provider)
        => provider.HasFlag(DataSourceProvider.Relational) && provider.HasFlag(DataSourceProvider.EntityFramework);
}
