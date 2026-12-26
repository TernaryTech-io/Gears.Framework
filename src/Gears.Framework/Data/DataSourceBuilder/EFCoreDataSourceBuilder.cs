using CliWrap;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Reflection;

namespace Gears.Data;

/// <summary>
/// Base class for Entity Framework Core data source builders. Implements database/table
/// creation via EF's <see cref="DatabaseFacade"/> and migration management via EF's design-time
/// services, leaving schema and update operations to the provider.
/// </summary>
/// <typeparam name="TData">The EF Core data source type the builder builds the store for.</typeparam>
public abstract class EFCoreDataSourceBuilder<TData> : DataSourceBuilder<TData>, IEntityFrameworkDataSourceBuilder
    where TData : DbContext, IDatabaseSource
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreDataSourceBuilder{TData}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the builder.</param>
    /// <param name="contextFactory">The factory used to open data source instances.</param>
    public EFCoreDataSourceBuilder(ILogger logger, IDataSourceFactory contextFactory)
        : base(logger, contextFactory)
    {
    }

    /// <summary>
    /// Creates the database. Reroutes to <see cref="CreateMigration()"/> when
    /// <see cref="MigrationSettings.Enabled"/> is set. When the database already exists, its
    /// tables are created instead.
    /// </summary>
    /// <param name="dropIfExists">
    /// Drop the existing store first. The database is dropped only when
    /// <see cref="DatabaseSettings.AllowsDestructiveChanges"/>; for a new database with
    /// <see cref="ProtectionSettings.NeverDeleteDatabase"/> set, its schemas are dropped instead;
    /// for an existing database nothing is dropped.
    /// </param>
    /// <returns>What happened; see <see cref="BuildResult"/>.</returns>
    public override BuildResult CreateDatabase(bool dropIfExists)
    {
        try
        {
            using var db = OpenDataSource();
            if (Settings.Migrations.Enabled && Settings.Provider.SupportsMigrations())
            {
                Logger.LogTrace("Migrations are enabled, rerouting to CreateMigration.");
                return CreateMigration();
            }
            if (dropIfExists)
            {
                if (Settings.AllowsDestructiveChanges)
                {
                    var deleted = DeleteDatabase();
                    if (!deleted.IsSuccess)
                        return deleted;
                }
                else if (Settings.Mode == DataSourceMode.NewDatabase)
                    DeleteSchema();
                else
                    Logger.LogWarning("'dropIfExists' was ignored: {DataSource} is configured as an existing database.", typeof(TData).Name);
            }
            return db.Database.EnsureCreated()
                ? BuildResult.Success($"Created the database for {typeof(TData).Name}.")
                : CreateTables();
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create the database for {typeof(TData).Name}.");
        }
    }

    /// <summary>
    /// Drops the database. Refused unless <see cref="DatabaseSettings.AllowsDestructiveChanges"/>.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult DeleteDatabase()
    {
        if (!Settings.AllowsDestructiveChanges)
            return Refuse(DeleteRefusedMessage);
        try
        {
            using var db = OpenDataSource();
            try
            {
                if (!db.Database.CanConnect())
                {
                    Logger.LogDebug("The database of {DataSource} did not exist; nothing to delete.", typeof(TData).Name);
                    return BuildResult.NoChanges($"The database of {typeof(TData).Name} didn't exist; there was nothing to delete.");
                }
                if (!db.Database.EnsureDeleted())
                    return BuildResult.NoChanges($"The database of {typeof(TData).Name} didn't exist; there was nothing to delete.");
                Logger.LogInformation("Deleted the database of {DataSource}.", typeof(TData).Name);
                return BuildResult.Success($"Deleted the database of {typeof(TData).Name}.");
            }
            catch (Exception ex)
            {
                // A database that can't be reached is treated as already deleted - but say so,
                // since a failed EnsureDeleted lands here too.
                Logger.LogWarning(ex, "Could not reach {DataSource} to delete it; treating it as already deleted.", typeof(TData).Name);
                return new BuildResult(BuildResultStatus.NoChanges,
                    $"Couldn't reach {typeof(TData).Name} to delete it, so it's treated as already deleted. {ex.Message}", ex);
            }
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to delete the database of {typeof(TData).Name}.");
        }
    }

    /// <summary>
    /// Creates this data source's tables that don't exist yet (and their schemas, indexes and
    /// foreign keys), creating the database first if needed. Existing tables are left as they
    /// are, so it's safe to call repeatedly and on a database other data sources share. Does
    /// nothing (<see cref="BuildResultStatus.NoChanges"/>) for non-relational providers.
    /// </summary>
    /// <remarks>
    /// The operations come from diffing an empty model against this one, as <c>EnsureCreated</c>
    /// does, filtered to the missing tables, and are run through the provider's migrations SQL
    /// generator, so no provider-specific SQL is needed. A foreign key from an existing table to a
    /// missing one isn't added; use migrations for changes to existing tables.
    /// </remarks>
    /// <inheritdoc/>
    public override BuildResult CreateTables()
    {
        try
        {
            using var db = OpenDataSource();
            if (!db.Database.IsRelational())
                return BuildResult.NoChanges($"{typeof(TData).Name} isn't relational, so it has no tables to create.");
            var creator = db.GetService<IRelationalDatabaseCreator>();
            if (!creator.Exists())
                creator.Create();

            var model = db.GetService<IDesignTimeModel>().Model;
            var tables = OwnTables(model);
            var missing = tables.Where(t => !TableExists(db, t)).ToHashSet();
            if (missing.Count == 0)
            {
                Logger.LogDebug("All {Count} tables of {DataSource} already exist.", tables.Count, typeof(TData).Name);
                return BuildResult.NoChanges($"All {tables.Count} tables of {typeof(TData).Name} already exist.");
            }
            var all = missing.Count == tables.Count;
            var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel())
                .Where(op => all || op switch
                {
                    CreateTableOperation table => missing.Contains((table.Name, table.Schema)),
                    CreateIndexOperation index => missing.Contains((index.Table, index.Schema)),
                    AddForeignKeyOperation foreignKey => missing.Contains((foreignKey.Table, foreignKey.Schema)),
                    EnsureSchemaOperation => true,
                    _ => false
                })
                .ToList();
            Execute(db, operations, model);
            var names = string.Join(", ", missing.Select(t => t.Name));
            Logger.LogInformation("Created {Count} missing tables for {DataSource}: {Tables}.", missing.Count, typeof(TData).Name, names);
            return BuildResult.Success($"Created {missing.Count} missing tables for {typeof(TData).Name}: {names}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create the tables of {typeof(TData).Name}.");
        }
    }

    /// <summary>
    /// Creates the missing tables (see <see cref="CreateTables"/>), then adds the columns existing
    /// tables are missing, for data sources kept up to date without migrations (such as a file
    /// store whose record gained properties). Nothing else is altered: columns aren't dropped,
    /// renamed or retyped. A new column that can't be null is added as nullable and filled with
    /// its type's default value (empty text for strings), so tables with rows take it; the
    /// record always writes a value afterwards.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult UpdateTables()
    {
        var created = CreateTables();
        if (!created.IsSuccess)
            return created;
        try
        {
            using var db = OpenDataSource();
            if (!db.Database.IsRelational())
                return created;
            var model = db.GetService<IDesignTimeModel>().Model;
            var operations = MissingColumns(db, model);
            if (operations.Count == 0)
                return created;
            // A column that can't be null is added as nullable, then filled with its type's default:
            // some databases (MySQL) don't allow defaults on text columns.
            var fills = operations.Where(c => !c.IsNullable && c.DefaultValueSql is null && c.ComputedColumnSql is null)
                .Select(c => (Column: c, Value: c.DefaultValue ?? (c.ClrType == typeof(string) ? "" : c.ClrType.IsValueType ? Activator.CreateInstance(c.ClrType) : null)))
                .Where(f => f.Value is not null)
                .ToList();
            foreach (var (column, _) in fills)
            {
                column.IsNullable = true;
                column.DefaultValue = null;
            }
            Execute(db, operations, model);
            var sql = db.GetService<ISqlGenerationHelper>();
            foreach (var (column, value) in fills)
                db.Database.ExecuteSqlRaw($"UPDATE {sql.DelimitIdentifier(column.Table, column.Schema)} SET {sql.DelimitIdentifier(column.Name)} = {{0}}", value!);
            var names = string.Join(", ", operations.Select(c => $"{c.Table}.{c.Name}"));
            Logger.LogInformation("Added {Count} missing columns for {DataSource}: {Columns}.", operations.Count, typeof(TData).Name, names);
            return BuildResult.Success($"{(created.Status == BuildResultStatus.NoChanges ? "" : created.Message + " ")}Added {operations.Count} missing columns for {typeof(TData).Name}: {names}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to add the missing columns of {typeof(TData).Name}.");
        }
    }

    /// <summary>The columns the model has that its existing tables don't, as operations adding them.</summary>
    private static List<AddColumnOperation> MissingColumns(DbContext db, IModel model)
    {
        // The model's own create-table operations carry each column's full definition.
        var definitions = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel())
            .OfType<CreateTableOperation>()
            .ToDictionary(t => (t.Name, t.Schema));
        List<AddColumnOperation> missing = [];
        foreach (var (table, definition) in definitions)
        {
            var existing = ExistingColumns(db, table);
            if (existing is null)
                continue;
            // SELECT * leaves out system columns (PostgreSQL's xmin), so a column it didn't return
            // is checked by name before it's added.
            foreach (var column in definition.Columns.Where(c => !existing.Contains(c.Name) && !ColumnExists(db, table, c.Name)))
            {
                column.Table = table.Name;
                column.Schema = table.Schema;
                missing.Add(column);
            }
        }
        return missing;
    }

    /// <summary>Whether <paramref name="table"/> has the column <paramref name="column"/>, by selecting it without reading rows.</summary>
    private static bool ColumnExists(DbContext db, (string Name, string? Schema) table, string column)
    {
        var sql = db.GetService<ISqlGenerationHelper>();
        db.Database.OpenConnection();
        try
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT {sql.DelimitIdentifier(column)} FROM {sql.DelimitIdentifier(table.Name, table.Schema)} WHERE 1 = 0";
            command.ExecuteNonQuery();
            return true;
        }
        catch (DbException)
        {
            return false;
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }

    /// <summary>The names of <paramref name="table"/>'s columns, read without reading rows; <see langword="null"/> when it doesn't exist.</summary>
    private static HashSet<string>? ExistingColumns(DbContext db, (string Name, string? Schema) table)
    {
        var sql = db.GetService<ISqlGenerationHelper>();
        db.Database.OpenConnection();
        try
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            // Identifiers can't be parameters; the name comes from the model and is delimited.
            command.CommandText = $"SELECT * FROM {sql.DelimitIdentifier(table.Name, table.Schema)} WHERE 1 = 0";
            using var reader = command.ExecuteReader();
            return new HashSet<string>(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName), StringComparer.OrdinalIgnoreCase);
        }
        catch (DbException)
        {
            return null;
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }

    /// <summary>
    /// Drops this data source's tables (other tables in the database are kept), their foreign
    /// keys first so the order doesn't matter. Refused for an existing database. Does nothing
    /// (<see cref="BuildResultStatus.NoChanges"/>) when the database doesn't exist.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult DeleteTables()
    {
        if (Settings.Mode == DataSourceMode.ExistingDatabase)
            return Refuse($"Refusing to drop tables: {typeof(TData).Name} is configured as an existing database.");
        try
        {
            using var db = OpenDataSource();
            if (!db.Database.IsRelational())
                return BuildResult.NotSupported($"{typeof(TData).Name} isn't relational, so this builder can't drop its tables.");
            if (!db.GetService<IRelationalDatabaseCreator>().Exists())
                return BuildResult.NoChanges($"The database of {typeof(TData).Name} doesn't exist, so there are no tables to drop.");
            var model = db.GetService<IDesignTimeModel>().Model;
            var existing = OwnTables(model).Where(t => TableExists(db, t)).ToHashSet();
            var tables = model.GetRelationalModel().Tables.Where(t => existing.Contains((t.Name, t.Schema))).ToList();
            var operations = new List<MigrationOperation>();
            operations.AddRange(tables.SelectMany(t => t.ForeignKeyConstraints.Select(fk =>
                new DropForeignKeyOperation { Name = fk.Name, Table = t.Name, Schema = t.Schema })));
            operations.AddRange(tables.Select(t => new DropTableOperation { Name = t.Name, Schema = t.Schema }));
            Execute(db, operations, model);
            Logger.LogInformation("Dropped {Count} tables of {DataSource}.", tables.Count, typeof(TData).Name);
            return tables.Count == 0
                ? BuildResult.NoChanges($"None of the tables of {typeof(TData).Name} exist; there was nothing to drop.")
                : BuildResult.Success($"Dropped {tables.Count} tables of {typeof(TData).Name}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to drop the tables of {typeof(TData).Name}.");
        }
    }

    /// <summary>
    /// Creates the schemas this data source's tables use, if they don't exist. Does nothing
    /// (<see cref="BuildResultStatus.NoChanges"/>) for providers without schemas and for
    /// non-relational providers.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult CreateSchema()
    {
        try
        {
            using var db = OpenDataSource();
            if (!db.Database.IsRelational())
                return BuildResult.NoChanges($"{typeof(TData).Name} isn't relational, so it has no schemas to create.");
            var model = db.GetService<IDesignTimeModel>().Model;
            var names = OwnTables(model).Select(t => t.Schema).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (names.Count == 0)
                return BuildResult.NoChanges($"The tables of {typeof(TData).Name} use the default schema; there are no schemas to create.");
            Execute(db, [.. names.Select(s => (MigrationOperation)new EnsureSchemaOperation { Name = s })], model);
            return BuildResult.Success($"Ensured the schemas of {typeof(TData).Name}: {string.Join(", ", names)}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create the schemas of {typeof(TData).Name}.");
        }
    }

    /// <summary>Same as <see cref="CreateSchema"/>.</summary>
    /// <inheritdoc/>
    public override BuildResult UpdateSchema()
        => CreateSchema();

    /// <summary>
    /// Drops this data source's tables (<see cref="DeleteTables"/>), then each schema they used
    /// that is now empty. The provider's default schema (<c>dbo</c>, <c>public</c>) and
    /// <see cref="ProtectionSettings.ProtectedSchemas"/> are never dropped, nor is a schema still
    /// holding other data sources' tables. Refused for an existing database.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult DeleteSchema()
    {
        var tables = DeleteTables();
        if (!tables.IsSuccess)
            return tables;
        try
        {
            using var db = OpenDataSource();
            if (!db.Database.IsRelational() || !db.GetService<IRelationalDatabaseCreator>().Exists())
                return tables;
            var model = db.GetService<IDesignTimeModel>().Model;
            var defaultSchema = Settings.Provider.DefaultSchema();
            var schemas = OwnTables(model).Select(t => t.Schema).OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(s => !s.Equals(defaultSchema, StringComparison.OrdinalIgnoreCase) && !Settings.IsProtectedSchema(s));
            List<string> dropped = [];
            foreach (var schema in schemas)
            {
                try
                {
                    Execute(db, [new DropSchemaOperation { Name = schema }], model);
                    dropped.Add(schema);
                    Logger.LogDebug("Dropped schema {Schema}.", schema);
                }
                catch (DbException ex)
                {
                    // Expected when another data source's tables share the schema.
                    Logger.LogDebug("Kept schema {Schema}: {Reason}", schema, ex.Message);
                }
            }
            return dropped.Count == 0
                ? tables
                : BuildResult.Success($"{tables.Message} Dropped the schemas {string.Join(", ", dropped)}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to drop the schemas of {typeof(TData).Name}.");
        }
    }

    /// <summary>
    /// Applies pending migrations when <see cref="MigrationSettings.Enabled"/>; otherwise creates
    /// the database, schemas and any missing tables (<see cref="CreateDatabase"/> without dropping).
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult UpdateDatabase()
        => Settings.Migrations.Enabled && Settings.Provider.SupportsMigrations()
            ? ApplyMigrations()
            : CreateDatabase(false);

    /// <summary>The (name, schema) of each table the model maps, including shared ones such as many-to-many join tables.</summary>
    private static List<(string Name, string? Schema)> OwnTables(IModel model)
        => [.. model.GetRelationalModel().Tables.Select(t => (t.Name, t.Schema)).Distinct()];

    /// <summary>Whether <paramref name="table"/> exists, by querying it without reading rows.</summary>
    private static bool TableExists(DbContext db, (string Name, string? Schema) table)
    {
        var sql = db.GetService<ISqlGenerationHelper>();
        db.Database.OpenConnection();
        try
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            // Identifiers can't be parameters; the name comes from the model and is delimited.
            command.CommandText = $"SELECT 1 FROM {sql.DelimitIdentifier(table.Name, table.Schema)} WHERE 1 = 0";
            command.ExecuteNonQuery();
            return true;
        }
        catch (DbException)
        {
            return false;
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }

    /// <summary>Generates <paramref name="operations"/>' SQL with the provider's migrations generator and runs it.</summary>
    private static void Execute(DbContext db, IReadOnlyList<MigrationOperation> operations, IModel model)
    {
        if (operations.Count == 0)
            return;
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations, model);
        db.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, db.GetService<IRelationalConnection>());
    }

    /// <inheritdoc/>
    public virtual BuildResult CreateMigration()
        => CreateMigration(typeof(TData).Name);

    /// <inheritdoc/>
    public virtual BuildResult CreateMigration(string migrationName)
    {
        try
        {
            // A fully qualified folder is used as given (created if missing); a relative one keeps
            // the old behavior: the project folder, with the migration in its Migrations folder.
            var explicitFolder = Path.IsPathFullyQualified(Settings.Migrations.Folder)
                ? Directory.CreateDirectory(Settings.Migrations.Folder).FullName
                : null;
            var folder = explicitFolder ?? CheckDirectory(Settings.Migrations.Folder);
            using var db = OpenDataSource();
            var scaffolder = CreateMigrationScaffolder(db);
            var migration = scaffolder.ScaffoldMigration(
                migrationName: migrationName,
                rootNamespace: RootNamespace);
            // No operations means no model changes. (Database.HasPendingModelChanges() can't be
            // asked first: it finalizes the cached snapshot model, and the scaffolder then diffs
            // against nothing and recreates every table.)
            if (!migration.MigrationCode.Contains("migrationBuilder.", StringComparison.Ordinal))
            {
                Logger.LogInformation("{DataSource} has no model changes since its last migration; none was created.", typeof(TData).Name);
                return BuildResult.NoChanges($"{typeof(TData).Name} has no model changes since its last migration, so none was created.");
            }
            scaffolder.Save(folder, migration, explicitFolder);
            Logger.LogInformation("Created migration {Migration}; build the project before applying it.", migrationName);
            return BuildResult.Success($"Created migration {migrationName}; build the project before applying it.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create migration {migrationName}.");
        }
    }

    /// <inheritdoc/>
    public virtual BuildResult ApplyMigrations()
    {
        try
        {
            using var db = OpenDataSource();
            var pending = db.Database.GetPendingMigrations().ToList();
            db.Database.Migrate();
            return pending.Count == 0
                ? BuildResult.NoChanges($"{typeof(TData).Name} has no pending migrations.")
                : BuildResult.Success($"Applied {pending.Count} migrations to {typeof(TData).Name}: {string.Join(", ", pending)}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to apply the migrations of {typeof(TData).Name}.");
        }
    }

    /// <inheritdoc/>
    public virtual Dictionary<string, string> ListMigrations()
    {
        Dictionary<string, string> migrations = [];
        try
        {
            using var db = OpenDataSource();
            foreach (var pending in db.Database.GetPendingMigrations())
                migrations.Add(pending, "Pending");
            foreach (var applied in db.Database.GetAppliedMigrations())
                migrations.Add(applied, "Applied");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to list migrations");
        }
        return migrations;
    }

    /// <inheritdoc/>
    public virtual BuildResult DeleteMigration(string migrationName, bool force = false)
    {
        try
        {
            var folder = CheckDirectory(Settings.Migrations.Folder);
            using var db = OpenDataSource();
            var scaffolder = CreateMigrationScaffolder(db);
            var migration = scaffolder.RemoveMigration(folder, RootNamespace, force, null);
            if (File.Exists(migration.MetadataFile))
                File.Delete(migration.MetadataFile);
            if (File.Exists(migration.MigrationFile))
                File.Delete(migration.MigrationFile);
            if (File.Exists(migration.SnapshotFile))
                File.Delete(migration.SnapshotFile);
            return BuildResult.Success($"Removed migration {migrationName}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to remove migration {migrationName}.");
        }
    }

    /// <summary>
    /// Generates the EF Core create script for the model, also writing it to
    /// <see cref="MigrationSettings.ScriptsDirectory"/> when
    /// <see cref="MigrationSettings.ExportScripts"/> is set.
    /// </summary>
    /// <inheritdoc/>
    public override string GenerateCreateScript()
    {
        using var db = ProviderFactory.OpenDataSource<TData>();
        var sql = db.Database.GenerateCreateScript();
        if (Settings.Migrations.ExportScripts)
        {
            Directory.CreateDirectory(Settings.Migrations.ScriptsDirectory);
            var path = Path.Combine(Settings.Migrations.ScriptsDirectory, $"{typeof(TData)}-creation-script.sql");
            File.WriteAllText(path, sql);
        }
        return sql;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Shells out to the <c>dotnet ef</c> tool, writing to
    /// <see cref="MigrationSettings.ScriptsDirectory"/>. Idempotent scripts are
    /// not supported for SQLite, so <paramref name="idempotent"/> is ignored there.
    /// </remarks>
    public virtual BuildResult GenerateMigrationScript(string? start = "0", string? end = null, bool idempotent = false)
    {
        try
        {
            using var db = OpenDataSource();
            if (db.ProviderType == DataSourceProvider.Sqlite)
                idempotent = false;

            var args = new List<string> { "ef", "migrations", "script" };
            if (start != null)
                args.Add(start);
            if (end != null)
                args.Add(end);
            args.AddRange(["--output", Settings.Migrations.ScriptsDirectory, "--context", typeof(TData).Name]);
            if (idempotent)
                args.Add("--idempotent");
            args.Add("--no-build");

            var result = Cli.Wrap("dotnet")
                .WithArguments(args)
                .WithValidation(CommandResultValidation.None)
                .ExecuteAsync()
                .Task.GetAwaiter().GetResult();
            if (result.ExitCode != 0)
                throw new Exception($"dotnet ef migrations script failed.");
            return BuildResult.Success($"Wrote the migration script for {typeof(TData).Name} to {Settings.Migrations.ScriptsDirectory}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create the migration script for {typeof(TData).Name}.");
        }
    }

    private string RootNamespace
        => Settings.Migrations.Assembly
                ?? Assembly.GetEntryAssembly()?.GetName().Name
                ?? Assembly.GetExecutingAssembly().GetName().Name
                ?? "Gears.Data";

    /// <summary>
    /// Builds EF's design-time service container for the context's database provider and
    /// resolves an <see cref="IMigrationsScaffolder"/> from it.
    /// </summary>
    private IMigrationsScaffolder CreateMigrationScaffolder(DbContext db)
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddDbContextDesignTimeServices(db);

        var provider = db.GetService<IDatabaseProvider>().Name;
        var providerAssembly = Assembly.Load(new AssemblyName(provider));
        var providerServicesAttribute = providerAssembly.GetCustomAttribute<DesignTimeProviderServicesAttribute>();
        var designTimeServicesType = providerAssembly.GetType(providerServicesAttribute!.TypeName, throwOnError: true);
        ((IDesignTimeServices)Activator.CreateInstance(designTimeServicesType!)!).ConfigureDesignTimeServices(serviceCollection);

        serviceCollection.AddEntityFrameworkDesignTimeServices();

        var serviceProvider = serviceCollection.BuildServiceProvider();
        return serviceProvider.GetRequiredService<IMigrationsScaffolder>();
    }

    /// <summary>
    /// Resolves the project directory migrations are written to: <paramref name="directory"/>
    /// when it is an existing absolute path, otherwise the current directory trimmed back to
    /// above any <c>bin</c> folder.
    /// </summary>
    /// <exception cref="Exception">The resolved directory doesn't exist or contains no project file.</exception>
    private static string CheckDirectory(string directory)
    {
        if (Path.IsPathFullyQualified(directory) && Directory.Exists(directory))
            return directory;
        var currentDir = Environment.CurrentDirectory;
        if (currentDir.Contains("bin"))
        {
            var segments = currentDir.Split('\\').TakeWhile(s => s != "bin");
            currentDir = string.Join('/', segments);
        }
        var projectDir = new DirectoryInfo(currentDir);
        if (!projectDir.Exists)
            throw new Exception("Project directory does not exist.");
        if (projectDir.GetFiles("*.csproj").Length == 0)
            throw new Exception("No project was found in the folder that was provided.");
        return projectDir.FullName;
    }
}
