using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// Base class for non-Entity-Framework data sources (files, document stores, APIs). Supplies
/// the query helpers, the non-generic <see cref="IDataSource"/> surface and version stamping,
/// leaving the storage-specific CRUD operations to derived classes.
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public abstract class DataSource<TRecord, TKey> : IDataSource<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSource{TRecord, TKey}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the data source.</param>
    public DataSource(ILogger logger)
    {
        _logger = logger;
    }

    /// <summary>The logger used by the data source.</summary>
    public ILogger Logger => _logger;

    /// <summary>Whether the data source allows read/write or read-only access.</summary>
    public DataAccessType AccessType { get; protected set; }

    /// <inheritdoc/>
    public bool ReadOnly => GetType().IsReadOnlyDataSource();

    /// <inheritdoc/>
    public DataSourceProvider ProviderType { get; protected set; }

    #region Synchronous
    /// <inheritdoc/>
    public abstract T Insert<T>(T record) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract int Insert<T>(IEnumerable<T> records) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract IQueryable<T> AsQueryable<T>() where T : class, TRecord;
    /// <inheritdoc/>
    public IEnumerable<T> Query<T>(Func<IQueryable<T>, IEnumerable<T>> query) where T : class, TRecord
        => query(AsQueryable<T>());
    /// <inheritdoc/>
    public T? Query<T>(Func<IQueryable<T>, T?> query) where T : class, TRecord
        => query(AsQueryable<T>());
    /// <inheritdoc/>
    public abstract void Delete<T>(TKey id) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract void Delete<T>(T record) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract void Delete<T>(IEnumerable<T> records) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract void Delete<T>(IEnumerable<TKey> ids) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract T Fetch<T>(TKey id) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract T Upsert<T>(T record) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract int Upsert<T>(IEnumerable<T> records) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract T Update<T>(T record) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract int Update<T>(IEnumerable<T> records) where T : class, TRecord;
    #endregion

    #region Asynchronous
    /// <inheritdoc/>
    public abstract Task<T> InsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<int> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public Task<IEnumerable<T>> QueryAsync<T>(Func<IQueryable<T>, Task<IEnumerable<T>>> query) where T : class, TRecord
        => query(AsQueryable<T>());
    /// <inheritdoc/>
    public Task<T?> QueryAsync<T>(Func<IQueryable<T>, Task<T?>> query, CancellationToken token = default) where T : class, TRecord
        => query(AsQueryable<T>());
    /// <inheritdoc/>
    public abstract Task DeleteAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task DeleteAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task DeleteAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<T> FetchAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<T> UpsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<int> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<T> UpdateAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;
    /// <inheritdoc/>
    public abstract Task<int> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;
    #endregion

    /// <summary>
    /// Stamps a record's <see cref="IRecord.Version"/> before it is written: a fresh
    /// <see cref="Version"/> for new records, otherwise the existing version is incremented.
    /// </summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record being written.</param>
    /// <param name="created">Whether the record is being created rather than updated.</param>
    /// <returns>The stamped record.</returns>
    protected virtual TRecord UpdateTimeStamps<T>(T record, bool created = false) where T : class, TRecord
    {
        if (created)
            record.Version = new Version();
        else
            record.Version++;
        return record;
    }

    /// <inheritdoc/>
    public abstract void Dispose();
    /// <inheritdoc/>
    public abstract bool TestConnection();
    /// <inheritdoc/>
    public abstract Task<bool> TestConnectionAsync(CancellationToken token = default);

    #region Non-generic -> generic dispatch
    /// <inheritdoc/>
    public IRecord Insert(IRecord record)
        => DataSourceDispatcher<TRecord, TKey>.Insert(this, record);
    /// <inheritdoc/>
    public int Insert(IEnumerable<IRecord> records)
        => DataSourceDispatcher<TRecord, TKey>.Insert(this, records);
    /// <inheritdoc/>
    public IRecord Fetch(Type typeOfRecord, IKey id)
        => DataSourceDispatcher<TRecord, TKey>.Fetch(this, typeOfRecord, id);
    /// <inheritdoc/>
    public IEnumerable<IRecord> Fetch(Type typeOfRecord, IEnumerable<IKey> ids)
        => DataSourceDispatcher<TRecord, TKey>.Fetch(this, typeOfRecord, ids);
    /// <inheritdoc/>
    public void Delete(Type typofRecord, IKey id)
        => DataSourceDispatcher<TRecord, TKey>.Delete(this, typofRecord, id);
    /// <inheritdoc/>
    public void Delete(IRecord record)
        => DataSourceDispatcher<TRecord, TKey>.Delete(this, record);
    /// <inheritdoc/>
    public void Delete(IEnumerable<IRecord> records)
        => DataSourceDispatcher<TRecord, TKey>.Delete(this, records);
    /// <inheritdoc/>
    public void Delete(Type typofRecord, IEnumerable<IKey> ids)
        => DataSourceDispatcher<TRecord, TKey>.Delete(this, typofRecord, ids);
    /// <inheritdoc/>
    public IRecord Upsert(IRecord record)
        => DataSourceDispatcher<TRecord, TKey>.Upsert(this, record);
    /// <inheritdoc/>
    public int Upsert(IEnumerable<IRecord> records)
        => DataSourceDispatcher<TRecord, TKey>.Upsert(this, records);
    /// <inheritdoc/>
    public IRecord Update(IRecord record)
        => DataSourceDispatcher<TRecord, TKey>.Update(this, record);
    /// <inheritdoc/>
    public int Update(IEnumerable<IRecord> records)
        => DataSourceDispatcher<TRecord, TKey>.Update(this, records);
    /// <inheritdoc/>
    public Task<IRecord> InsertAsync(IRecord record, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.InsertAsync(this, record, token);
    /// <inheritdoc/>
    public Task<int> InsertAsync(IEnumerable<IRecord> records, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.InsertAsync(this, records, token);
    /// <inheritdoc/>
    public Task<IRecord> FetchAsync(Type typeOfRecord, IKey id, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.FetchAsync(this, typeOfRecord, id, token);
    /// <inheritdoc/>
    public Task<IEnumerable<IRecord>> FetchAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.FetchAsync(this, typeOfRecord, ids, token);
    /// <inheritdoc/>
    public Task DeleteAsync(Type typeOfRecord, IKey id, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.DeleteAsync(this, typeOfRecord, id, token);
    /// <inheritdoc/>
    public Task DeleteAsync(IEnumerable<IRecord> records, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.DeleteAsync(this, records, token);
    /// <inheritdoc/>
    public Task DeleteAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.DeleteAsync(this, typeOfRecord, ids, token);
    /// <inheritdoc/>
    public Task<IRecord> UpsertAsync(IRecord record, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.UpsertAsync(this, record, token);
    /// <inheritdoc/>
    public Task<int> UpsertAsync(IEnumerable<IRecord> records, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.UpsertAsync(this, records, token);
    /// <inheritdoc/>
    public Task<IRecord> UpdateAsync(IRecord record, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.UpdateAsync(this, record, token);
    /// <inheritdoc/>
    public Task<int> UpdateAsync(IEnumerable<IRecord> records, CancellationToken token = default)
        => DataSourceDispatcher<TRecord, TKey>.UpdateAsync(this, records, token);
    #endregion
}
