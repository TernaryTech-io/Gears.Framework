using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// Creates data source instances (e.g. a <c>DbContext</c> per operation) and data source builders.
/// </summary>
public interface IDataSourceFactory
{
    /// <summary>
    /// The provider's settings: those of the first record interface registered with it. A data
    /// source's own are <see cref="SettingsFor"/>.
    /// </summary>
    DataSourceSettings Settings { get; }

    /// <summary>
    /// The settings a data source (or builder) type is created with: those registered for its
    /// record interface, so two interfaces on one provider (an application's own database and an
    /// existing one) keep their own. <see cref="Settings"/> for a type without its own, such as a
    /// file store.
    /// </summary>
    /// <param name="dataSourceType">The data source or file store type.</param>
    DataSourceSettings SettingsFor(Type dataSourceType) => Settings;

    /// <summary>The logger factory used to create loggers for the instances created.</summary>
    ILoggerFactory LogFactory { get; }

    /// <summary>The service provider used to resolve dependencies of the instances created.</summary>
    IServiceProvider ServiceProvider { get; }

    /// <summary>Resolves a data source builder of the given type from <see cref="ServiceProvider"/>.</summary>
    /// <param name="builderType">The builder type to resolve.</param>
    IDataSourceBuilder? CreateBuilder(Type builderType);

    /// <summary>Resolves a data source builder of type <typeparamref name="TBuilder"/> from <see cref="ServiceProvider"/>.</summary>
    /// <typeparam name="TBuilder">The builder type to resolve.</typeparam>
    TBuilder? CreateBuilder<TBuilder>()
        where TBuilder : IDataSourceBuilder;

    /// <summary>Creates a new instance of the given data source type. The caller owns (and must dispose) it.</summary>
    /// <param name="type">The data source type to create.</param>
    IDataSource OpenDataSource(Type type);
    /// <summary>
    /// Create a new file storage instance for this provider type.</summary>
    IFileStore OpenFileStore(Type type);

    /// <summary>Create a new file storage instance for this provider type.</summary>
    /// <typeparam name="T">The type of file storage to open</typeparam>
    T OpenFileStore<T>() where T : class, IFileStore;
        
    /// <summary>Creates a new instance of data source <typeparamref name="T"/>. The caller owns (and must dispose) it.</summary>
    /// <typeparam name="T">The data source type to create.</typeparam>
    T OpenDataSource<T>() where T : class, IDataSource;
}
