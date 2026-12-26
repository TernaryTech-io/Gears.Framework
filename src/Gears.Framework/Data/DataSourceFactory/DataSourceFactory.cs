using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// Base class for data source factories. Holds the provider options (settings and configuration
/// action) and services needed to create data sources; derived classes implement the actual creation.
/// </summary>
public abstract class DataSourceFactory : IDataSourceFactory
{
    private readonly ILoggerFactory _logFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly IDataSourceProviderOptions _providerOptions;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceFactory"/> class.
    /// </summary>
    /// <param name="serviceProvider">The service provider used to resolve dependencies.</param>
    /// <param name="providerOptions">The options (settings and configuration action) for the provider.</param>
    /// <param name="logFactory">The logger factory used to create loggers.</param>
    public DataSourceFactory(IServiceProvider serviceProvider, IDataSourceProviderOptions providerOptions, ILoggerFactory logFactory)
    {
        _providerOptions = providerOptions;
        _logFactory = logFactory;
        _serviceProvider = serviceProvider;
    }

    /// <summary>The options (settings and configuration action) for the provider.</summary>
    protected virtual IDataSourceProviderOptions ProviderOptions => _providerOptions;

    /// <inheritdoc/>
    public DataSourceSettings Settings => ProviderOptions.Settings;

    /// <summary>
    /// The options a data source type is created with: those registered for its record interface
    /// (keyed by it, see <see cref="DependenctInjectionExtentions.AddDataSource"/>), otherwise
    /// <see cref="ProviderOptions"/>.
    /// </summary>
    /// <param name="dataSourceType">The data source or file store type.</param>
    protected IDataSourceProviderOptions OptionsFor(Type dataSourceType)
        => dataSourceType.RecordInterfaceType() is { } recordInterface
            && ServiceProvider.GetKeyedService<IDataSourceProviderOptions>(recordInterface) is { } options
            ? options
            : ProviderOptions;

    /// <inheritdoc/>
    public DataSourceSettings SettingsFor(Type dataSourceType) => OptionsFor(dataSourceType).Settings;

    /// <inheritdoc/>
    public ILoggerFactory LogFactory => _logFactory;

    /// <inheritdoc/>
    public IServiceProvider ServiceProvider => _serviceProvider;

    /// <inheritdoc/>
    public virtual IDataSourceBuilder? CreateBuilder(Type builderType)
        => (IDataSourceBuilder?)ServiceProvider.GetRequiredService(builderType);

    /// <inheritdoc/>
    public virtual TBuilder? CreateBuilder<TBuilder>()
        where TBuilder : IDataSourceBuilder
        => (TBuilder?)CreateBuilder(typeof(TBuilder));

    /// <inheritdoc/>
    public abstract T OpenDataSource<T>() where T : class, IDataSource;

    /// <inheritdoc/>
    public abstract IFileStore OpenFileStore(Type type);

    /// <inheritdoc/>
    public abstract T OpenFileStore<T>() where T : class, IFileStore;

    /// <inheritdoc/>
    public abstract IDataSource OpenDataSource(Type type);
}
