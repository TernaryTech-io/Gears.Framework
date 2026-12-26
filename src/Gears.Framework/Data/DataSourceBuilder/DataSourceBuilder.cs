using Microsoft.Extensions.Logging;
using System.Reflection;

namespace Gears.Data;

/// <summary>
/// Base class for data source builders. Resolves the record interface served by
/// <typeparamref name="TData"/> and the concrete record types implementing it, and leaves the
/// store-specific create/update/delete operations to derived classes.
/// </summary>
/// <typeparam name="TData">The data source type the builder builds the store for.</typeparam>
public abstract class DataSourceBuilder<TData> : IDataSourceBuilder
    where TData : class, IDataSource
{
    private readonly ILogger _logger;
    private readonly IDataSourceFactory _providerFactory;
    private readonly List<Type> _entityTypes;
    private readonly Type _recordInterface;
    private readonly DataSourceProvider _dataSourceProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceBuilder{TData}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the builder.</param>
    /// <param name="contextFactory">The factory used to open data source instances.</param>
    /// <exception cref="ArgumentNullException"><typeparamref name="TData"/> does not declare a record interface.</exception>
    /// <exception cref="AttributeNotAppliedException">The builder class has no <see cref="DataSourceProviderAttribute"/>.</exception>
    public DataSourceBuilder(ILogger logger, IDataSourceFactory contextFactory)
    {
        _providerFactory = contextFactory;
        _logger = logger;
        _recordInterface = typeof(TData).RecordInterfaceType() ?? throw new ArgumentNullException(nameof(RecordInterface));
        _entityTypes = _recordInterface.GetRecordTypesForInterface();
        var att = GetType().GetCustomAttribute<DataSourceProviderAttribute>()
            ?? throw new AttributeNotAppliedException("Every data source builder should reference a datasource that uses the DataSourceProviderAttribute for dynamic context generation.", typeof(DataSourceProviderAttribute));
        _dataSourceProvider = att.ProviderType;
    }

    /// <summary>
    /// The concrete record types served by the data source, grouped by resolved schema (see
    /// <see cref="DatabaseSettings.ResolveSchema"/>); the key is empty for providers without schemas.
    /// </summary>
    public IEnumerable<IGrouping<string, Type>> EntityTypes
        => _entityTypes.GroupBy(t => Settings.ResolveSchema(t.GetSchema()) ?? string.Empty);

    /// <summary>The record interface served by the data source.</summary>
    public Type RecordInterface => _recordInterface;

    /// <summary>The provider declared by the builder's <see cref="DataSourceProviderAttribute"/>.</summary>
    public DataSourceProvider DataSourceProvider => _dataSourceProvider;

    /// <inheritdoc/>
    public DatabaseSettings Settings => (DatabaseSettings)ProviderFactory.SettingsFor(typeof(TData));

    /// <inheritdoc/>
    public IDataSourceFactory ProviderFactory => _providerFactory;

    /// <inheritdoc/>
    public ILogger Logger => _logger;

    /// <summary>Opens a new instance of the data source.</summary>
    /// <exception cref="ReadOnlyDataSourceException">The data source is read-only.</exception>
    public TData OpenDataSource()
    {
        var db = ProviderFactory.OpenDataSource<TData>();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        return db;
    }

    IDataSource IDataSourceBuilder.OpenDataSource()
        => OpenDataSource();

    /// <inheritdoc/>
    public bool TestConnection()
    {
        using var db = ProviderFactory.OpenDataSource<TData>();
        return db.TestConnection();
    }

    /// <summary>Logs <paramref name="message"/> as a warning and returns it as <see cref="BuildResultStatus.Refused"/>.</summary>
    protected BuildResult Refuse(string message)
    {
        Logger.LogWarning("{Message}", message);
        return BuildResult.Refused(message);
    }

    /// <summary>Logs <paramref name="exception"/> with <paramref name="message"/> as an error and returns them as <see cref="BuildResultStatus.Failed"/>.</summary>
    protected BuildResult Fail(Exception exception, string message)
    {
        Logger.LogError(exception, "{Message}", message);
        return BuildResult.Failed($"{message} {exception.Message}", exception);
    }

    /// <summary>The message for a refused deletion, shared by the providers.</summary>
    protected string DeleteRefusedMessage
        => $"Refusing to delete {typeof(TData).Name}: it is an existing database or deletion is disabled.";

    /// <inheritdoc/>
    public abstract BuildResult CreateDatabase(bool dropIfExists);
    /// <inheritdoc/>
    public abstract BuildResult UpdateDatabase();
    /// <inheritdoc/>
    public abstract BuildResult DeleteDatabase();
    /// <inheritdoc/>
    public abstract BuildResult CreateSchema();
    /// <inheritdoc/>
    public abstract BuildResult UpdateSchema();
    /// <inheritdoc/>
    public abstract BuildResult DeleteSchema();
    /// <inheritdoc/>
    public abstract BuildResult CreateTables();
    /// <inheritdoc/>
    public abstract BuildResult UpdateTables();
    /// <inheritdoc/>
    public abstract BuildResult DeleteTables();
    /// <inheritdoc/>
    public abstract string GenerateCreateScript();
}
