using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Api.Controllers;

/// <summary>
/// A REST surface over <see cref="IDataSourceBuilder"/> (and, for Entity Framework providers,
/// <see cref="IEntityFrameworkDataSourceBuilder"/>) for every registered record interface, so
/// databases, schemas, tables and migrations can be managed without provider-specific code. The
/// interface is named as for <see cref="DynamicController"/>: <c>POST api/directory-record/builder/tables</c>
/// creates <c>IDirectoryRecord</c>'s tables. The same routes under <c>builder/files</c> act on the
/// provider's file store.
/// </summary>
/// <remarks>
/// <para>
/// Only exposed after <see cref="TernaryDataApiExtensions.AddTernaryDataBuilderApi"/>, and every
/// action requires the <see cref="PolicyName"/> authorization policy: these calls can drop
/// databases, so register that policy with whatever restriction suits the application.
/// </para>
/// <para>
/// Builder methods return a <see cref="BuildResult"/>, whose status is an HTTP status code. Each
/// operation responds with that code and a <see cref="BuilderResult"/> holding the builder's
/// message and what it logged: 200 when it changed the store, 208 when nothing needed changing,
/// 403 for refusals required by <see cref="DatabaseSettings.Protection"/> or
/// <see cref="DataSourceMode.ExistingDatabase"/>, 500 when it failed, and 501 when the provider
/// can't do it.
/// </para>
/// <para><c>builder</c> is reserved under each interface, so a record type named <c>Builder</c> can't be reached through <see cref="DynamicController"/>.</para>
/// </remarks>
/// <param name="serviceProvider">Constructs the builders.</param>
/// <param name="dataSourceResolver">Maps the route names to a registered configuration.</param>
/// <param name="loggerFactory">Creates the application loggers the builders' logs are forwarded to.</param>
[Route("api/{interface}/builder")]
[Route("api/{interface}/builder/{store:regex(^files$)}")]
[Authorize(Policy = PolicyName)]
public class BuilderController(
    IServiceProvider serviceProvider,
    IDataSourceProviderResolver dataSourceResolver,
    ILoggerFactory loggerFactory
    ) : TernaryDataControllerBase(dataSourceResolver)
{
    /// <summary>
    /// The authorization policy every action requires. <see cref="TernaryDataApiExtensions.AddTernaryDataBuilderApi"/>
    /// registers it as "any authenticated user" unless the application registers its own.
    /// </summary>
    public const string PolicyName = "TernaryData.Builder";

    /// <summary>The <c>store</c> route value that selects the file store's builder.</summary>
    public const string FileStore = "files";

    /// <summary>Describes the builder and its settings, without the connection string.</summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="store"><c>files</c> for the file store's builder; otherwise the data source's.</param>
    [HttpGet]
    public IActionResult Info([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
    {
        var target = Resolve(interfaceName, store);
        var builder = target.Create(new BuilderLog());
        var settings = builder.Settings;
        return Ok(new BuilderInfo(
            target.DataSourceType.RecordInterfaceType()?.Name ?? interfaceName,
            target.Config.DataSourceProvider.ToString(),
            target.DataSourceType.Name,
            DisplayName(target.BuilderType),
            settings.Mode.ToString(),
            settings.DatabaseName,
            settings.Schema,
            settings.AllowsDestructiveChanges,
            settings.Protection.ProtectedSchemas,
            builder is IEntityFrameworkDataSourceBuilder,
            settings.Migrations.Enabled,
            target.Config.FileStorageBuilder != null,
            target.DataSourceType.RecordInterfaceType()?.GetRecordTypesForInterface().Select(t => t.Name).ToList() ?? []));
    }

    /// <summary>Tests whether the data source can be reached (<see cref="IDataSourceBuilder.TestConnection"/>).</summary>
    [HttpGet("connection")]
    public IActionResult TestConnection([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.TestConnection), b => b.TestConnection()
            ? BuildResult.Success("The data source can be reached.")
            : BuildResult.Failed("The data source can't be reached."));

    /// <summary>Creates the database (<see cref="IDataSourceBuilder.CreateDatabase"/>).</summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="store"><c>files</c> for the file store's builder; otherwise the data source's.</param>
    /// <param name="dropIfExists">Drop the existing database first, where the settings allow it.</param>
    [HttpPost("database")]
    public IActionResult CreateDatabase([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store, [FromQuery] bool dropIfExists = false)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.CreateDatabase), b => b.CreateDatabase(dropIfExists));

    /// <summary>Brings the database up to date with the model (<see cref="IDataSourceBuilder.UpdateDatabase"/>).</summary>
    [HttpPut("database")]
    public IActionResult UpdateDatabase([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.UpdateDatabase), b => b.UpdateDatabase());

    /// <summary>Deletes the database (<see cref="IDataSourceBuilder.DeleteDatabase"/>).</summary>
    [HttpDelete("database")]
    public IActionResult DeleteDatabase([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.DeleteDatabase), b => b.DeleteDatabase());

    /// <summary>Creates the schemas the record types use (<see cref="IDataSourceBuilder.CreateSchema"/>).</summary>
    [HttpPost("schema")]
    public IActionResult CreateSchema([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.CreateSchema), b => b.CreateSchema());

    /// <summary>Brings the schemas up to date with the record types (<see cref="IDataSourceBuilder.UpdateSchema"/>).</summary>
    [HttpPut("schema")]
    public IActionResult UpdateSchema([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.UpdateSchema), b => b.UpdateSchema());

    /// <summary>Drops the data source's tables and then its unprotected, now-empty schemas (<see cref="IDataSourceBuilder.DeleteSchema"/>).</summary>
    [HttpDelete("schema")]
    public IActionResult DeleteSchema([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.DeleteSchema), b => b.DeleteSchema());

    /// <summary>Creates the missing tables for the record types (<see cref="IDataSourceBuilder.CreateTables"/>).</summary>
    [HttpPost("tables")]
    public IActionResult CreateTables([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.CreateTables), b => b.CreateTables());

    /// <summary>Brings the tables up to date with the record types (<see cref="IDataSourceBuilder.UpdateTables"/>).</summary>
    [HttpPut("tables")]
    public IActionResult UpdateTables([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.UpdateTables), b => b.UpdateTables());

    /// <summary>Drops the data source's tables (<see cref="IDataSourceBuilder.DeleteTables"/>).</summary>
    [HttpDelete("tables")]
    public IActionResult DeleteTables([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Run(interfaceName, store, nameof(IDataSourceBuilder.DeleteTables), b => b.DeleteTables());

    /// <summary>The script that creates the store for the current model (<see cref="IDataSourceBuilder.GenerateCreateScript"/>), as plain text.</summary>
    [HttpGet("script")]
    [Produces("text/plain")]
    public IActionResult GenerateCreateScript([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Content(Resolve(interfaceName, store).Create(new BuilderLog()).GenerateCreateScript(), "text/plain");

    #region Migrations
    /// <summary>
    /// Lists the migrations, keyed by id, with a status of <c>Pending</c> or <c>Applied</c>
    /// (<see cref="IEntityFrameworkDataSourceBuilder.ListMigrations"/>).
    /// </summary>
    [HttpGet("migrations")]
    public IActionResult ListMigrations([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => Ok(new SortedDictionary<string, string>(Migrations(interfaceName, store, new BuilderLog()).ListMigrations(), StringComparer.Ordinal));

    /// <summary>
    /// Scaffolds a migration into <see cref="MigrationSettings.Folder"/> on the server
    /// (<see cref="IEntityFrameworkDataSourceBuilder.CreateMigration()"/>). It can't be applied until
    /// the project containing it is rebuilt.
    /// </summary>
    [HttpPost("migrations")]
    public IActionResult CreateMigration([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => RunMigrations(interfaceName, store, nameof(IEntityFrameworkDataSourceBuilder.CreateMigration), b => b.CreateMigration());

    /// <summary>Applies the pending migrations (<see cref="IEntityFrameworkDataSourceBuilder.ApplyMigrations"/>).</summary>
    [HttpPost("migrations/apply")]
    public IActionResult ApplyMigrations([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store)
        => RunMigrations(interfaceName, store, nameof(IEntityFrameworkDataSourceBuilder.ApplyMigrations), b => b.ApplyMigrations());

    /// <summary>
    /// Writes a SQL script for a range of migrations to <see cref="MigrationSettings.ScriptsDirectory"/>
    /// on the server (<see cref="IEntityFrameworkDataSourceBuilder.GenerateMigrationScript"/>).
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="store"><c>files</c> for the file store's builder; otherwise the data source's.</param>
    /// <param name="start">The migration to start from; <c>0</c> for the beginning.</param>
    /// <param name="end">The migration to end at; omit for the latest.</param>
    /// <param name="idempotent">Generate a script that can run against a database at any migration.</param>
    [HttpPost("migrations/script")]
    public IActionResult GenerateMigrationScript([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store,
        [FromQuery] string? start = "0", [FromQuery] string? end = null, [FromQuery] bool idempotent = false)
        => RunMigrations(interfaceName, store, nameof(IEntityFrameworkDataSourceBuilder.GenerateMigrationScript),
            b => b.GenerateMigrationScript(start, end, idempotent));

    /// <summary>
    /// Removes the most recent migration (<see cref="IEntityFrameworkDataSourceBuilder.DeleteMigration"/>).
    /// The builder always removes the most recent one, so <paramref name="name"/> must name it
    /// (its full id or the name after the timestamp); anything else is refused with 409.
    /// </summary>
    /// <param name="interfaceName">The record interface, in train case without the 'I'.</param>
    /// <param name="store"><c>files</c> for the file store's builder; otherwise the data source's.</param>
    /// <param name="name">The most recent migration's id or name.</param>
    /// <param name="force">Remove it even if it has been applied.</param>
    [HttpDelete("migrations/{name}")]
    public IActionResult DeleteMigration([FromRoute(Name = "interface")] string interfaceName, [FromRoute] string? store,
        [FromRoute] string name, [FromQuery] bool force = false)
    {
        var target = Resolve(interfaceName, store);
        var log = new BuilderLog();
        var builder = AsMigrations(target, target.Create(log));
        var latest = builder.ListMigrations().Keys.Max(StringComparer.Ordinal)
            ?? throw ApiException.NotFound("There are no migrations.");
        if (!latest.Equals(name, StringComparison.OrdinalIgnoreCase) && !latest.EndsWith("_" + name, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict($"Only the most recent migration, '{latest}', can be removed.");
        return Result(nameof(IEntityFrameworkDataSourceBuilder.DeleteMigration), builder.DeleteMigration(latest, force), log);
    }
    #endregion

    /// <summary>The builder resolved for a route: its configuration and the data source it builds.</summary>
    private readonly record struct Target(DataSourceConfiguration Config, Type DataSourceType, Type BuilderType, Func<BuilderLog, IDataSourceBuilder> Create);

    private Target Resolve(string interfaceName, string? store)
    {
        var config = ResolveConfiguration(interfaceName);
        var files = string.Equals(store, FileStore, StringComparison.OrdinalIgnoreCase);
        var (dataSourceType, builderType) = files
            ? (config.FileStorageType, config.FileStorageBuilder)
            : (config.DataSourceType, config.BuilderType);
        if (dataSourceType == null || builderType == null)
            throw ApiException.NotFound(files
                ? $"The {config.DataSourceProvider} provider has no file store builder."
                : $"The {config.DataSourceProvider} provider has no builder.");
        return new(config, dataSourceType, builderType, log => CreateBuilder(builderType, log));
    }

    /// <summary>
    /// Constructs the builder with a logger that records into <paramref name="log"/> as well as
    /// logging normally. Builders take their logger and factory in the constructor; the factory
    /// comes from the container.
    /// </summary>
    private IDataSourceBuilder CreateBuilder(Type builderType, BuilderLog log)
    {
        var logger = Activator.CreateInstance(typeof(BuilderLogger<>).MakeGenericType(builderType), loggerFactory.CreateLogger(builderType), log)!;
        return (IDataSourceBuilder)ActivatorUtilities.CreateInstance(serviceProvider, builderType, logger);
    }

    private IActionResult Run(string interfaceName, string? store, string operation, Func<IDataSourceBuilder, BuildResult> action)
    {
        var log = new BuilderLog();
        var builder = Resolve(interfaceName, store).Create(log);
        return Result(operation, Invoke(builder, operation, action), log);
    }

    private IActionResult RunMigrations(string interfaceName, string? store, string operation, Func<IEntityFrameworkDataSourceBuilder, BuildResult> action)
    {
        var log = new BuilderLog();
        var target = Resolve(interfaceName, store);
        var builder = AsMigrations(target, target.Create(log));
        return Result(operation, Invoke(builder, operation, action), log);
    }

    private IEntityFrameworkDataSourceBuilder Migrations(string interfaceName, string? store, BuilderLog log)
    {
        var target = Resolve(interfaceName, store);
        return AsMigrations(target, target.Create(log));
    }

    private static IEntityFrameworkDataSourceBuilder AsMigrations(Target target, IDataSourceBuilder builder)
        => builder as IEntityFrameworkDataSourceBuilder
            ?? throw new ApiException(StatusCodes.Status501NotImplemented, $"The {target.Config.DataSourceProvider} builder doesn't manage migrations.");

    /// <summary>
    /// Runs a builder operation. An exception it throws is logged (through the builder's logger, so
    /// it is also recorded for the response) and reported as a <see cref="BuildResult"/>, as the
    /// builders themselves do: <see cref="BuildResultStatus.NotSupported"/> for
    /// <see cref="NotImplementedException"/> and <see cref="NotSupportedException"/>, otherwise
    /// <see cref="BuildResultStatus.Failed"/>.
    /// </summary>
    private static BuildResult Invoke<TBuilder>(TBuilder builder, string operation, Func<TBuilder, BuildResult> action)
        where TBuilder : IDataSourceBuilder
    {
        try
        {
            return action(builder);
        }
        catch (Exception ex) when (ex is NotImplementedException or NotSupportedException)
        {
            builder.Logger.LogWarning("{Operation} isn't supported: {Reason}", operation, ex.Message);
            return new BuildResult(BuildResultStatus.NotSupported, $"{operation} isn't supported by this provider. {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            builder.Logger.LogError(ex, "{Operation} failed.", operation);
            return BuildResult.Failed($"{operation} failed. {ex.Message}", ex);
        }
    }

    /// <summary>A type's name with its generic arguments, e.g. <c>SqliteDataSourceBuilder&lt;DemoDb&gt;</c>.</summary>
    private static string DisplayName(Type type)
        => type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GenericTypeArguments.Select(DisplayName))}>"
            : type.Name;

    private ObjectResult Result(string operation, BuildResult result, BuilderLog log)
        => StatusCode(result.StatusCode,
            new BuilderResult(operation, result.IsSuccess, result.Status, result.Message, result.Exception?.Message, log.Entries));
}
