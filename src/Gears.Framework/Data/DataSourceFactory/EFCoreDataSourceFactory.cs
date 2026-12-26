using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Gears.Data;

/// <summary>
/// Creates Entity Framework Core data sources. Builds a <see cref="DbContextOptionsBuilder"/>,
/// applies the provider's configuration action to it, then constructs the requested
/// <see cref="IDatabaseSource"/> through dependency injection.
/// </summary>
/// <remarks>
/// The options are given the factory's <see cref="ILoggerFactory"/> before the provider's
/// configuration runs, so EF Core's own logs (e.g. <c>Executed DbCommand (N ms)</c> under the
/// <c>Microsoft.EntityFrameworkCore.Database.Command</c> category) reach the application's
/// logging. A configuration action may still add <c>LogTo</c> or replace the logger factory.
/// </remarks>
public class EFCoreDataSourceFactory : DataSourceFactory
{
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreDataSourceFactory"/> class.
    /// </summary>
    /// <param name="sp">The service provider used to resolve dependencies.</param>
    /// <param name="options">The options (settings and configuration action) for the provider.</param>
    /// <param name="logFactory">The logger factory used to create loggers.</param>
    public EFCoreDataSourceFactory(IServiceProvider sp, IDataSourceProviderOptions options, ILoggerFactory logFactory)
        : base(sp, options, logFactory)
    {
        _logger = logFactory.CreateLogger(GetType());
    }

    /// <summary>The factory's own logger.</summary>
    protected ILogger Logger => _logger;

    /// <inheritdoc/>
    public override T OpenDataSource<T>()
        => (T)OpenDataSource(typeof(T));

    /// <inheritdoc/>
    /// <remarks>
    /// The data source is constructed with the provider's <see cref="DatabaseSettings"/>, the
    /// configured <see cref="DbContextOptions"/> and a logger for <paramref name="type"/>.
    /// </remarks>
    public override IDatabaseSource OpenDataSource(Type type)
    {
        InvalidTypeException.ThrowIfNotValid<IDatabaseSource>(type);
        return (IDatabaseSource)Create(type);
    }

    /// <inheritdoc/>
    public override IFileStore OpenFileStore(Type type)
    {
        InvalidTypeException.ThrowIfNotValid<IFileStore>(type);
        return (IFileStore)Create(type);
    }

    /// <inheritdoc/>
    public override T OpenFileStore<T>()
        => (T)OpenFileStore(typeof(T));

    /// <summary>The provider's file store type (in its assembly); null when it has none.</summary>
    private Type? FileStoreType => (_fileStoreType ??= new Lazy<Type?>(() => ITernaryData.GetFileStorageType(GetType().Assembly, default))).Value;
    private Lazy<Type?>? _fileStoreType;

    /// <summary>A file store on another data source's settings: the same database.</summary>
    private object CreateWith(Type type, DatabaseSettings settings, Delegate optionsAction)
    {
        var ob = new DbContextOptionsBuilder();
        ob.UseLoggerFactory(LogFactory);
        optionsAction.DynamicInvoke(settings, ob);
        return ActivatorUtilities.CreateInstance(ServiceProvider, type, [settings, ob.Options, LogFactory.CreateLogger(type)]);
    }

    private object Create(Type type)
    {
        var start = Stopwatch.GetTimestamp();
        var ob = new DbContextOptionsBuilder();
        ob.UseLoggerFactory(LogFactory);
        var options = OptionsFor(type);
        var settings = (DatabaseSettings)options.Settings;
        options.OptionsAction.DynamicInvoke(settings, ob);
        var instance = ActivatorUtilities.CreateInstance(ServiceProvider, type, [settings, ob.Options, LogFactory.CreateLogger(type)]);
        // A data source links its records' File properties in its own database's file store.
        if (instance is IFileLinking linking and not IFileStore && FileStoreType is { } fileStore)
            linking.LinksFileStore = () => (IFileStore)CreateWith(fileStore, settings, options.OptionsAction);
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Opened {DataSource} in {ElapsedMs:F2} ms.", type.Name, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return instance;
    }
}
