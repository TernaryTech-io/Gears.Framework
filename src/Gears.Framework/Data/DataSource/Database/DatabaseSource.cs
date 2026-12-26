using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// Base class for non-Entity-Framework database data sources (e.g. LiteDB).
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public abstract class DatabaseSource<TRecord, TKey> : DataSource<TRecord, TKey>, IDatabaseSource<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseSource{TRecord, TKey}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the data source.</param>
    public DatabaseSource(ILogger logger) : base(logger)
    {

    }
    /// <summary>
    /// The provider declared by the class's <see cref="DataSourceProviderAttribute"/>, or
    /// <see cref="DataSourceProvider.Database"/> when none is applied.
    /// </summary>
    public new DataSourceProvider ProviderType => GetType().DataSourceProviderType() ?? DataSourceProvider.Database;

    /// <summary>The database schema records are stored in.</summary>
    public abstract string Schema { get; }

    /// <inheritdoc/>
    public abstract string GetConnectionString();
}
