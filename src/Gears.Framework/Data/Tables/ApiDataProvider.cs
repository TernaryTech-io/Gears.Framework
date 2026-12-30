using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tables;

/// <summary>The API provider's options: a data source's settings.</summary>
public sealed class ApiProviderOptions : DataSourceProviderOptions<DatabaseSettings, ApiDataSourceOptions>
{
}

/// <summary>Creates API data sources, each with the client its own connection opens (<see cref="ITableClientFactory"/>).</summary>
/// <param name="sp">The service provider used to resolve dependencies.</param>
/// <param name="options">The options of the first record interface registered.</param>
/// <param name="reads">What was read a moment ago.</param>
/// <param name="logFactory">The logger factory used to create loggers.</param>
public sealed class ApiDataSourceFactory(IServiceProvider sp, ApiProviderOptions options, TableReads reads, ILoggerFactory logFactory)
    : DataSourceFactory(sp, options, logFactory)
{
    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">No <see cref="ITableClientFactory"/> is registered, or it can't open the connection.</exception>
    public override IDataSource OpenDataSource(Type type)
    {
        var own = (ApiProviderOptions)OptionsFor(type);
        var client = ServiceProvider.GetService<ITableClientFactory>()
            ?? throw new InvalidOperationException($"No {nameof(ITableClientFactory)} is registered, so {type.Name} has nothing to reach its API with.");
        var source = new ApiDataSourceOptions { Client = client.Open(own.Settings.ConnectionString), Reads = reads };
        own.OptionsAction(own.Settings, source);
        return (IDataSource)ActivatorUtilities.CreateInstance(ServiceProvider, type, source, own.Settings, LogFactory.CreateLogger(type));
    }

    /// <inheritdoc/>
    public override T OpenDataSource<T>() => (T)OpenDataSource(typeof(T));

    /// <summary>Not supported: an API's tables store no files.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override IFileStore OpenFileStore(Type type) => throw NoFiles();

    /// <inheritdoc cref="OpenFileStore(Type)"/>
    public override T OpenFileStore<T>() => throw NoFiles();

    internal static NotSupportedException NoFiles() => new("An API data source stores no files.");
}

/// <summary>The base data source provider for API data sources: what application code injects.</summary>
/// <typeparam name="TData">The data source type operations are delegated to.</typeparam>
/// <typeparam name="TRecord">The record interface served by this provider.</typeparam>
[DataSourceProvider(DataSourceProvider.Api)]
public abstract class ApiDataProvider<TData, TRecord> : DataSourceProvider<TData, TRecord, Key>
    where TRecord : IRecord
    where TData : class, IDataSource<TRecord, Key>
{
    /// <summary>Initializes a new instance of the <see cref="ApiDataProvider{TData, TRecord}"/> class.</summary>
    /// <param name="logger">The logger used by the provider.</param>
    /// <param name="factory">The factory used to open data source instances.</param>
    protected ApiDataProvider(ILogger logger, ApiDataSourceFactory factory) : base(logger, factory)
    {
    }

    /// <summary>
    /// Deletes the records in one call. One at a time would be wrong here, not only slow: a key
    /// that's a row's number names another row once a row above it is gone.
    /// </summary>
    /// <inheritdoc/>
    public override void Delete<T>(IEnumerable<Key> ids)
    {
        using var timer = Time(nameof(Delete), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Delete<T>(ids);
    }

    /// <inheritdoc cref="Delete{T}(IEnumerable{Key})"/>
    public override void Delete<T>(IEnumerable<T> records) => Delete<T>(records.Select(r => r.Id).OfType<Key>().ToList());

    /// <inheritdoc cref="Delete{T}(IEnumerable{Key})"/>
    public override async Task DeleteAsync<T>(IEnumerable<Key> ids, CancellationToken token = default)
    {
        using var timer = Time(nameof(DeleteAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        await db.DeleteAsync<T>(ids, token);
    }

    /// <inheritdoc cref="Delete{T}(IEnumerable{Key})"/>
    public override Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default)
        => DeleteAsync<T>(records.Select(r => r.Id).OfType<Key>().ToList(), token);

    /// <summary>Not supported: an API's tables store no files.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public override IFileStore OpenFileStore() => throw ApiDataSourceFactory.NoFiles();
}

/// <summary>Registers API data sources.</summary>
public static class ApiDataSourceExtensions
{
    /// <summary>
    /// Registers an API data source for a record interface. The application registers an
    /// <see cref="ITableClientFactory"/> too, which opens the connection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="interfaceType">The record interface served by the data source.</param>
    /// <param name="settings">The data source's settings; the connection string is what the client factory opens.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <exception cref="TernaryDataSettingsException">The settings have validation errors.</exception>
    public static IServiceCollection UseApiDataSource(this IServiceCollection services, Type interfaceType, DatabaseSettings settings)
    {
        settings.Provider = DataSourceProvider.Api;
        var results = settings.Validate();
        if (results.Any(r => r.Severity == SettingsSeverity.Error))
            throw new TernaryDataSettingsException(interfaceType.Name, results);
        services.TryAddSingleton(_ => new TableReads());
        // Not ITernaryData.GetDynamicConfiguraton: that looks for one provider per assembly, and this one is in the framework's own.
        services.RegisterDataSourceProvider(new DataSourceConfiguration
        {
            DataSourceProvider = DataSourceProvider.Api,
            OptionsType = typeof(ApiProviderOptions),
            FactoryType = typeof(ApiDataSourceFactory),
            DataSourceType = ITernaryData.GetDataSourceType(interfaceType, DataSourceProvider.Api),
            ServiceType = ITernaryData.GetDataServiceType(interfaceType.Assembly, interfaceType, DataSourceProvider.Api),
            ProviderOptions = new ApiProviderOptions { Settings = settings }
        });
        return services.AddKeyedSingleton<DatabaseSettings>(interfaceType, settings);
    }

    /// <inheritdoc cref="UseApiDataSource(IServiceCollection, Type, DatabaseSettings)"/>
    /// <typeparam name="TInterface">The record interface served by the data source.</typeparam>
    public static IServiceCollection UseApiDataSource<TInterface>(this IServiceCollection services, DatabaseSettings settings) where TInterface : class, IRecord
        => services.UseApiDataSource(typeof(TInterface), settings);
}
