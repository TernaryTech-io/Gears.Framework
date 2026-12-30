using Gears.Code;

namespace Gears.Data.Code;

/// <summary>
/// Adds the classes Gears.Data discovers for a category. Discovery only looks in the record
/// interface's own assembly (<c>ITernaryData.GetDataSourceType</c>, <c>GetDataServiceType</c>), so
/// a model library carries a data source and a provider class for each category, bound to the
/// provider the library is built for.
/// </summary>
public static class DataSourceSpecExtensions
{
    /// <summary>The base types and constructor shape of one provider.</summary>
    private sealed record ProviderShape(
        string Namespace,
        string DataSourceBase,
        string ProviderBase,
        string Factory,
        bool EntityFramework,
        string? Options = null,
        string Package = "");

    private static readonly Dictionary<DataSourceProvider, ProviderShape> Shapes = new()
    {
        [DataSourceProvider.Sqlite] = new("Gears.Data.Sqlite", "SqliteDataSource", "SqliteProvider", "SqliteDataSourceFactory", true),
        [DataSourceProvider.MsSql] = new("Gears.Data.MsSql", "MsSqlDataSource", "MsSqlDataSourceProvider", "MsSqlDataSourceFactory", true),
        [DataSourceProvider.PgSql] = new("Gears.Data.PgSql", "PgSqlDataSource", "PgSqlDataProvider", "PgSqlDataSourceFactory", true),
        [DataSourceProvider.MySql] = new("Gears.Data.MySql", "MySqlDataSource", "MySqlDataSourceProvider", "MySqlDataSourceFactory", true),
        [DataSourceProvider.Snowflake] = new("Gears.Data.Snowflake", "SnowflakeDataSource", "SnowflakeDataSourceProvider", "SnowflakeDataSourceFactory", true),
        [DataSourceProvider.Cosmos] = new("Gears.Data.Cosmos", "CosmosDataSource", "CosmosDataSourceProvider", "CosmosDataSourceFactory", true),
        [DataSourceProvider.DuckDb] = new("Gears.Data.DuckDb", "DuckDbDataSource", "DuckDbDataSourceProvider", "DuckDbDataSourceFactory", true),
        [DataSourceProvider.MongoDb] = new("Gears.Data.MongoDb", "MongoDbDataSource", "MongoDbDataProvider", "MongoDbDataSourceFactory", true),
        [DataSourceProvider.LiteDb] = new("Gears.Data.LiteDb", "LiteDbDataSource", "LiteDbDataProvider", "LiteDbDataSourceFactory", false, "LiteDbOptions"),
        // Part of Gears.Framework: an API's own code is its client, which the application registers.
        [DataSourceProvider.Api] = new("Gears.Data.Tables", "ApiDataSource", "ApiDataProvider", "ApiDataSourceFactory", false, "ApiDataSourceOptions", "Gears.Framework"),
    };

    /// <summary>The providers a model library can be generated for.</summary>
    public static IReadOnlyCollection<DataSourceProvider> SupportedProviders => Shapes.Keys;

    /// <summary>The data source class name for a category: <c>IOnlineShop</c> → <c>OnlineShopDb</c>.</summary>
    public static string DataSourceName(CodeInterface category) => $"{RecordSpecExtensions.CategoryBaseName(category)}Db";

    /// <summary>The provider class name for a category: <c>IOnlineShop</c> → <c>OnlineShopProvider</c>.</summary>
    public static string ProviderName(CodeInterface category) => $"{RecordSpecExtensions.CategoryBaseName(category)}Provider";

    /// <summary>
    /// Adds <c>{Category}Db</c> and <c>{Category}Provider</c> for <paramref name="provider"/>,
    /// replacing ones added for another provider. The data source passes its constructor
    /// arguments to the provider's base data source; the provider takes a typed logger and the
    /// provider's factory.
    /// </summary>
    /// <param name="assembly">The spec.</param>
    /// <param name="category">The record interface.</param>
    /// <param name="provider">The provider the data source is for.</param>
    /// <param name="readOnly">
    /// Marks the data source <c>[ReadOnlyAccess]</c>: its writes throw, as for an existing
    /// database the application may only read.
    /// </param>
    /// <exception cref="NotSupportedException">The provider isn't in <see cref="SupportedProviders"/>.</exception>
    public static (CodeClass DataSource, CodeClass Provider) HasDataSource(this CodeAssembly assembly, CodeInterface category, DataSourceProvider provider,
        bool readOnly = false)
    {
        if (!Shapes.TryGetValue(provider, out var shape))
            throw new NotSupportedException($"Generating data sources for {provider} isn't supported.");

        var dataSourceName = DataSourceName(category);
        var providerName = ProviderName(category);
        assembly.Classes.RemoveAll(c => c.Name == dataSourceName || c.Name == providerName);

        var self = new CodeTypeRef(dataSourceName, category.Namespace);
        var record = new CodeTypeRef(category.Name, category.Namespace);

        var dataSource = assembly.HasClass(dataSourceName);
        dataSource.BaseClass = new CodeTypeRef(shape.DataSourceBase, shape.Namespace, self, record);
        dataSource.Namespace = category.Namespace;
        dataSource.Description = $"The {provider} data source for {category.Name}. Generated; changing the project's provider replaces it.";
        if (readOnly)
            dataSource.HasAttribute<ReadOnlyAccessAttribute>();
        dataSource.HasConstructor(c =>
        {
            if (shape.EntityFramework)
            {
                c.HasParameter(Parameter("settings", new CodeTypeRef(nameof(DatabaseSettings), "Gears.Data")))
                 .HasParameter(Parameter("options", new CodeTypeRef("DbContextOptions", "Microsoft.EntityFrameworkCore")))
                 .HasParameter(Parameter("logger", new CodeTypeRef("ILogger", "Microsoft.Extensions.Logging")))
                 .CallsBase("settings", "options", "logger");
            }
            else
            {
                c.HasParameter(Parameter("options", new CodeTypeRef(shape.Options!, shape.Namespace)))
                 .HasParameter(Parameter("settings", new CodeTypeRef(nameof(DatabaseSettings), "Gears.Data")))
                 .HasParameter(Parameter("logger", new CodeTypeRef("ILogger", "Microsoft.Extensions.Logging")))
                 .CallsBase("options", "settings", "logger");
            }
        });

        var service = assembly.HasClass(providerName);
        service.BaseClass = new CodeTypeRef(shape.ProviderBase, shape.Namespace, self, record);
        service.Namespace = category.Namespace;
        service.Description = $"The {provider} provider for {category.Name}: what application code injects. Generated.";
        service.HasConstructor(c => c
            .HasParameter(Parameter("logger", new CodeTypeRef("ILogger", "Microsoft.Extensions.Logging", new CodeTypeRef(providerName, category.Namespace))))
            .HasParameter(Parameter("factory", new CodeTypeRef(shape.Factory, shape.Namespace)))
            .CallsBase("logger", "factory"));

        assembly.AsRecordLibrary();
        assembly.AddReferenceOnce(new CodeAssemblyReference(shape.Package.Length > 0 ? shape.Package : shape.Namespace));
        assembly.AddReferenceOnce(new CodeAssemblyReference("Microsoft.Extensions.Logging.Abstractions"));
        if (shape.EntityFramework)
            assembly.AddReferenceOnce(new CodeAssemblyReference("Microsoft.EntityFrameworkCore"));
        return (dataSource, service);
    }

    /// <summary>
    /// Adds a data source and provider for every category in <paramref name="assembly"/>, for
    /// <paramref name="provider"/>.
    /// </summary>
    public static CodeAssembly HasDataSources(this CodeAssembly assembly, DataSourceProvider provider)
    {
        foreach (var category in assembly.Interfaces.Where(IsCategory).ToList())
            assembly.HasDataSource(category, provider);
        return assembly;
    }

    /// <summary>Whether <paramref name="codeInterface"/> is a category: it derives from <see cref="IRecord"/>.</summary>
    public static bool IsCategory(CodeInterface codeInterface)
        => codeInterface.BaseInterfaces.Any(i => i.Name == nameof(IRecord));

    private static CodeParameter Parameter(string name, CodeTypeRef type) => new() { Name = name, Type = type };
}