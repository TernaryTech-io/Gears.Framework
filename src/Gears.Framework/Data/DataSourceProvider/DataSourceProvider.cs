using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Gears.Data;

/// <summary>
/// The generic base for data source providers. Implements every CRUD operation by opening a
/// fresh <typeparamref name="TData"/> from the <see cref="IDataSourceFactory"/>, delegating to it,
/// and disposing it. Provider-specific subclasses mostly just bind the type parameters.
/// </summary>
/// <typeparam name="TData">The data source type operations are delegated to.</typeparam>
/// <typeparam name="TRecord">The record interface (or base type) served by this provider.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public abstract class DataSourceProvider<TData, TRecord, TKey> : IDataSourceProvider<TRecord, TKey>
    where TData : class, IDataSource<TRecord, TKey>, IDataSource
    where TRecord : IRecord
    where TKey : class, IKey
{
    private readonly ILogger _logger;
    private readonly IDataSourceFactory _providerFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceProvider{TData, TRecord, TKey}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the provider.</param>
    /// <param name="contextFactory">The factory used to open data source instances.</param>
    public DataSourceProvider(ILogger logger, IDataSourceFactory contextFactory)
    {
        _providerFactory = contextFactory;
        _logger = logger;
    }

    /// <inheritdoc/>
    public ILogger Logger => _logger;

    /// <inheritdoc/>
    public IDataSourceFactory ProviderFactory => _providerFactory;

    /// <summary>
    /// Opens a data source, runs <paramref name="action"/> against it, then disposes it (which,
    /// for EF Core sources, saves pending changes).
    /// </summary>
    /// <param name="action">The work to perform.</param>
    public void Execute(Action<TData> action)
    {
        using var timer = Time(nameof(Execute), typeof(TRecord));
        using var datasource = OpenDataSource();
        action(datasource);
    }

    void IDataSourceProvider.Execute<TSource>(Action<TSource> action)
        => Execute(ds => action((TSource)(IDataSource)ds));

    /// <summary>Opens a new data source instance. The caller owns (and must dispose) it.</summary>
    public virtual TData OpenDataSource()
        => _providerFactory.OpenDataSource<TData>();

    IDataSource IDataSourceProvider.OpenDataSource()
        => OpenDataSource();

    /// <summary>
    /// Starts timing an operation; disposing the result logs its duration at Debug. Declare it
    /// before the data source's <c>using</c> so the measurement includes the save on dispose.
    /// </summary>
    protected OperationTimer Time(string operation, Type recordType)
        => new(Logger, GetType().Name, operation, recordType);

    /// <summary>Logs an operation's duration at Debug when disposed (see <see cref="Time"/>).</summary>
    protected readonly struct OperationTimer : IDisposable
    {
        private readonly ILogger? _logger;
        private readonly string _provider;
        private readonly string _operation;
        private readonly Type _recordType;
        private readonly long _start;

        internal OperationTimer(ILogger logger, string provider, string operation, Type recordType)
        {
            _logger = logger.IsEnabled(LogLevel.Debug) ? logger : null;
            _provider = provider;
            _operation = operation;
            _recordType = recordType;
            _start = Stopwatch.GetTimestamp();
        }

        /// <summary>Logs the elapsed time.</summary>
        public void Dispose()
            => _logger?.LogDebug("{Provider}.{Operation} {RecordType} finished in {ElapsedMs:F1} ms.",
                _provider, _operation, _recordType.Name, Stopwatch.GetElapsedTime(_start).TotalMilliseconds);
    }

    #region Delete
    /// <inheritdoc/>
    public virtual void Delete<T>(TKey id) where T : class, TRecord
    {
        using var timer = Time(nameof(Delete), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Delete<T>(id);
    }

    /// <inheritdoc/>
    /// <remarks>Records whose key isn't a <typeparamref name="TKey"/> are ignored.</remarks>
    public virtual void Delete<T>(T record) where T : class, TRecord
    {
        if (record.Id is TKey k)
            Delete<T>(k);
    }

    /// <summary>
    /// Deletes records by running <paramref name="action"/> against the record set and the open
    /// data source.
    /// </summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="action">Selects and deletes records using the data source.</param>
    public virtual void Delete<T>(Action<IQueryable<T>, TData> action) where T : class, TRecord
    {
        using var timer = Time(nameof(Delete), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        action(db.AsQueryable<T>(), db);
    }

    void IDataSourceProvider<TRecord, TKey>.Delete<T>(Action<IQueryable<T>, IDataSource<TRecord, TKey>> action)
        => Delete(action);

    /// <inheritdoc/>
    public virtual void Delete<T>(IEnumerable<TKey> ids) where T : class, TRecord
    {
        foreach (var id in ids)
            Delete<T>(id);
    }

    /// <inheritdoc/>
    public virtual void Delete<T>(IEnumerable<T> records) where T : class, TRecord
    {
        foreach (var record in records)
            Delete(record);
    }

    /// <inheritdoc/>
    public virtual async Task DeleteAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(DeleteAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        await db.DeleteAsync<T>(id, token);
        await SaveAsync(db, token);
    }

    /// <inheritdoc/>
    /// <remarks>Records whose key isn't a <typeparamref name="TKey"/> are ignored.</remarks>
    public virtual Task DeleteAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
        => record.Id is TKey k ? DeleteAsync<T>(k, token) : Task.CompletedTask;

    /// <inheritdoc cref="Delete{T}(Action{IQueryable{T}, TData})"/>
    /// <param name="action">Selects and deletes records using the data source.</param>
    /// <param name="token">A token to cancel the operation.</param>
    public virtual Task DeleteAsync<T>(Action<IQueryable<T>, TData> action, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Delete(action), token);

    Task IDataSourceProvider<TRecord, TKey>.DeleteAsync<T>(Action<IQueryable<T>, IDataSource<TRecord, TKey>> action, CancellationToken token)
        => DeleteAsync<T>(action, token);

    /// <inheritdoc/>
    public virtual async Task DeleteAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord
    {
        foreach (var id in ids)
            await DeleteAsync<T>(id, token);
    }

    /// <inheritdoc/>
    public virtual async Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
    {
        foreach (var record in records)
            await DeleteAsync(record, token);
    }
    #endregion

    #region Fetch
    /// <inheritdoc/>
    public virtual T Fetch<T>(TKey id) where T : class, TRecord
    {
        using var timer = Time(nameof(Fetch), typeof(T));
        using var db = OpenDataSource();
        return db.Fetch<T>(id);
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Fetch<T>(IEnumerable<TKey> ids) where T : class, TRecord
    {
        using var timer = Time(nameof(Fetch), typeof(T));
        using var db = OpenDataSource();
        List<T> records = [];
        foreach (var id in ids)
            records.Add(db.Fetch<T>(id));
        return records;
    }

    /// <inheritdoc/>
    public virtual async Task<T> FetchAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(FetchAsync), typeof(T));
        using var db = OpenDataSource();
        return await db.FetchAsync<T>(id, token);
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> FetchAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(FetchAsync), typeof(T));
        using var db = OpenDataSource();
        List<T> records = [];
        foreach (var id in ids)
            records.Add(await db.FetchAsync<T>(id, token));
        return records;
    }
    #endregion

    #region Find
    /// <inheritdoc/>
    public virtual T? Find<T>(Func<IQueryable<T>, T?> predicate) where T : class, TRecord
    {
        using var timer = Time(nameof(Find), typeof(T));
        using var db = OpenDataSource();
        return predicate(db.AsQueryable<T>());
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Find<T>(Func<IQueryable<T>, IEnumerable<T>> predicate) where T : class, TRecord
    {
        using var timer = Time(nameof(Find), typeof(T));
        using var db = OpenDataSource();
        return predicate(db.AsQueryable<T>()).ToList();
    }

    /// <inheritdoc/>
    public virtual async Task<T?> FindAsync<T>(Func<IQueryable<T>, CancellationToken, Task<T?>> predicate, CancellationToken token = default)
        where T : class, TRecord
    {
        using var timer = Time(nameof(FindAsync), typeof(T));
        using var db = OpenDataSource();
        return await predicate(db.AsQueryable<T>(), token);
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> FindAsync<T>(Func<IQueryable<T>, CancellationToken, Task<IEnumerable<T>>> predicate, CancellationToken token = default)
        where T : class, TRecord
    {
        using var timer = Time(nameof(FindAsync), typeof(T));
        using var db = OpenDataSource();
        return await predicate(db.AsQueryable<T>(), token);
    }
    #endregion

    #region Insert
    /// <inheritdoc/>
    public virtual T Insert<T>(T record) where T : class, TRecord
    {
        using var timer = Time(nameof(Insert), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var value = db.Insert(record);
        record.Id = value.Id;
        return record;
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Insert<T>(IEnumerable<T> records) where T : class, TRecord
    {
        using var timer = Time(nameof(Insert), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Insert(records);
        return records;
    }

    /// <inheritdoc/>
    public virtual T Insert<T>(Action<T> insertAction) where T : class, TRecord, new()
    {
        T record = new();
        insertAction(record);
        return Insert(record);
    }

    /// <inheritdoc/>
    public virtual async Task<T> InsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(InsertAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var value = await db.InsertAsync(record, token);
        record.Id = value.Id;
        await SaveAsync(db, token);
        return record;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default)
        where T : class, TRecord
    {
        using var timer = Time(nameof(InsertAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var list = records as IReadOnlyCollection<T> ?? [.. records];
        await db.InsertAsync(list, token);
        await SaveAsync(db, token);
        return list;
    }

    /// <inheritdoc/>
    public virtual async Task<T> InsertAsync<T>(Action<T, CancellationToken> insertAction, CancellationToken token = default) where T : class, TRecord, new()
    {
        using var timer = Time(nameof(InsertAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        T record = new();
        insertAction(record, token);
        var value = await db.InsertAsync(record, token);
        await SaveAsync(db, token);
        return value;
    }
    #endregion

    #region Update
    /// <inheritdoc/>
    public virtual T Update<T>(T record) where T : class, TRecord
    {
        using var timer = Time(nameof(Update), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Update(record);
        return record;
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Update<T>(IEnumerable<T> records) where T : class, TRecord
    {
        using var timer = Time(nameof(Update), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Update(records);
        return records;
    }

    /// <inheritdoc/>
    public virtual T Update<T>(Func<IQueryable<T>, T> predicate) where T : class, TRecord
    {
        using var timer = Time(nameof(Update), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var record = predicate(db.AsQueryable<T>());
        if (!TracksChanges(db))
            WriteBack(db, record);
        return record;
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Update<T>(Func<IQueryable<T>, IEnumerable<T>> predicate)
        where T : class, TRecord
    {
        using var timer = Time(nameof(Update), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var records = predicate(db.AsQueryable<T>()).ToList();
        if (!TracksChanges(db))
            db.Update(records);
        return records;
    }

    /// <inheritdoc/>
    public virtual async Task<T> UpdateAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(UpdateAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        await db.UpdateAsync(record, token);
        await SaveAsync(db, token);
        return record;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(UpdateAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var list = records as IReadOnlyCollection<T> ?? [.. records];
        await db.UpdateAsync(list, token);
        await SaveAsync(db, token);
        return list;
    }

    /// <inheritdoc/>
    public virtual async Task<T> UpdateAsync<T>(Func<IQueryable<T>, CancellationToken, Task<T>> predicate, CancellationToken token = default)
        where T : class, TRecord
    {
        using var timer = Time(nameof(UpdateAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var record = await predicate(db.AsQueryable<T>(), token);
        if (!TracksChanges(db))
            await WriteBackAsync(db, record, token);
        await SaveAsync(db, token);
        return record;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> UpdateAsync<T>(Func<IQueryable<T>, CancellationToken, Task<IEnumerable<T>>> predicate, CancellationToken token = default)
        where T : class, TRecord
    {
        using var timer = Time(nameof(UpdateAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var records = (await predicate(db.AsQueryable<T>(), token)).ToList();
        if (!TracksChanges(db))
            await db.UpdateAsync(records, token);
        await SaveAsync(db, token);
        return records;
    }

    /// <summary>
    /// Whether the data source saves changes made to the records it returned (EF Core's change
    /// tracking). The query-based updates write the selected records back explicitly otherwise.
    /// </summary>
    private static bool TracksChanges(TData db)
        => db is Microsoft.EntityFrameworkCore.DbContext;

    /// <summary>
    /// Saves a change-tracking data source's pending changes asynchronously, so that disposing it
    /// afterwards has nothing left to save synchronously. Other data sources write as they go.
    /// </summary>
    private static async Task SaveAsync(object db, CancellationToken token)
    {
        if (db is Microsoft.EntityFrameworkCore.DbContext context && context.ChangeTracker.HasChanges())
            await context.SaveChangesAsync(token);
    }

    /// <summary>Saves a record selected by a query-based update, unless the query returned none.</summary>
    private static void WriteBack<T>(TData db, T? record) where T : class, TRecord
    {
        if (record != null)
            db.Update(record);
    }

    /// <inheritdoc cref="WriteBack"/>
    private static async Task WriteBackAsync<T>(TData db, T? record, CancellationToken token) where T : class, TRecord
    {
        if (record != null)
            await db.UpdateAsync(record, token);
    }
    #endregion

    #region Upsert
    /// <inheritdoc/>
    public virtual T Upsert<T>(T record) where T : class, TRecord
    {
        using var timer = Time(nameof(Upsert), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Upsert(record);
        return record;
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Upsert<T>(IEnumerable<T> records) where T : class, TRecord
    {
        using var timer = Time(nameof(Upsert), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        db.Upsert(records);
        return records;
    }

    /// <inheritdoc/>
    public virtual async Task<T> UpsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(UpsertAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        await db.UpsertAsync(record, token);
        await SaveAsync(db, token);
        return record;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
    {
        using var timer = Time(nameof(UpsertAsync), typeof(T));
        using var db = OpenDataSource();
        ReadOnlyDataSourceException.ThrowIfReadOnly(db);
        var list = records as IReadOnlyCollection<T> ?? [.. records];
        await db.UpsertAsync(list, token);
        await SaveAsync(db, token);
        return list;
    }
    #endregion

    #region Non-generic -> generic dispatch
    /// <inheritdoc/>
    public IRecord Insert(IRecord record)
    {
        using var timer = Time(nameof(Insert), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        return db.Insert(record);
    }

    /// <inheritdoc/>
    public IEnumerable<IRecord> Insert(IEnumerable<IRecord> records)
    {
        using var timer = Time(nameof(Insert), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        db.Insert(records);
        return records;
    }

    /// <inheritdoc/>
    public IRecord Fetch(Type typeOfRecord, IKey id)
    {
        using var timer = Time(nameof(Fetch), typeOfRecord);
        using IDataSource db = OpenDataSource();
        return db.Fetch(typeOfRecord, id);
    }

    /// <inheritdoc/>
    public IEnumerable<IRecord> Fetch(Type typeOfRecord, IEnumerable<IKey> ids)
    {
        using var timer = Time(nameof(Fetch), typeOfRecord);
        using IDataSource db = OpenDataSource();
        return db.Fetch(typeOfRecord, ids);
    }

    /// <inheritdoc/>
    public void Delete(Type typeOfRecord, IKey id)
    {
        using var timer = Time(nameof(Delete), typeOfRecord);
        using IDataSource db = OpenDataSource();
        db.Delete(typeOfRecord, id);
    }

    /// <inheritdoc/>
    public void Delete(IRecord record)
    {
        using var timer = Time(nameof(Delete), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        db.Delete(record);
    }

    /// <inheritdoc/>
    public void Delete(IEnumerable<IRecord> records)
    {
        using var timer = Time(nameof(Delete), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        db.Delete(records);
    }

    /// <inheritdoc/>
    public void Delete(Type typeOfRecord, IEnumerable<IKey> ids)
    {
        using var timer = Time(nameof(Delete), typeOfRecord);
        using IDataSource db = OpenDataSource();
        db.Delete(typeOfRecord, ids);
    }

    /// <inheritdoc/>
    public IRecord Upsert(IRecord record)
    {
        using var timer = Time(nameof(Upsert), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        return db.Upsert(record);
    }

    /// <inheritdoc/>
    public IEnumerable<IRecord> Upsert(IEnumerable<IRecord> records)
    {
        using var timer = Time(nameof(Upsert), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        db.Upsert(records);
        return records;
    }

    /// <inheritdoc/>
    public IRecord Update(IRecord record)
    {
        using var timer = Time(nameof(Update), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        return db.Update(record);
    }

    /// <inheritdoc/>
    public IEnumerable<IRecord> Update(IEnumerable<IRecord> records)
    {
        using var timer = Time(nameof(Update), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        db.Update(records);
        return records;
    }

    /// <inheritdoc/>
    public async Task<IRecord> InsertAsync(IRecord record, CancellationToken token = default)
    {
        using var timer = Time(nameof(InsertAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        var result = await db.InsertAsync(record, token);
        await SaveAsync(db, token);
        return result;
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<IRecord>> InsertAsync(IEnumerable<IRecord> records, CancellationToken token = default)
    {
        using var timer = Time(nameof(InsertAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        await db.InsertAsync(records, token);
        await SaveAsync(db, token);
        return records;
    }

    /// <inheritdoc/>
    public async Task<IRecord> FetchAsync(Type typeOfRecord, IKey id, CancellationToken token = default)
    {
        using var timer = Time(nameof(FetchAsync), typeOfRecord);
        using IDataSource db = OpenDataSource();
        return await db.FetchAsync(typeOfRecord, id, token);
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<IRecord>> FetchAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default)
    {
        using var timer = Time(nameof(FetchAsync), typeOfRecord);
        using IDataSource db = OpenDataSource();
        return await db.FetchAsync(typeOfRecord, ids, token);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(Type typeOfRecord, IKey id, CancellationToken token = default)
    {
        using var timer = Time(nameof(DeleteAsync), typeOfRecord);
        using IDataSource db = OpenDataSource();
        await db.DeleteAsync(typeOfRecord, id, token);
        await SaveAsync(db, token);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(IEnumerable<IRecord> records, CancellationToken token = default)
    {
        using var timer = Time(nameof(DeleteAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        await db.DeleteAsync(records, token);
        await SaveAsync(db, token);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default)
    {
        using var timer = Time(nameof(DeleteAsync), typeOfRecord);
        using IDataSource db = OpenDataSource();
        await db.DeleteAsync(typeOfRecord, ids, token);
        await SaveAsync(db, token);
    }

    /// <inheritdoc/>
    public async Task<IRecord> UpsertAsync(IRecord record, CancellationToken token = default)
    {
        using var timer = Time(nameof(UpsertAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        var result = await db.UpsertAsync(record, token);
        await SaveAsync(db, token);
        return result;
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<IRecord>> UpsertAsync(IEnumerable<IRecord> records, CancellationToken token = default)
    {
        using var timer = Time(nameof(UpsertAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        await db.UpsertAsync(records, token);
        await SaveAsync(db, token);
        return records;
    }

    /// <inheritdoc/>
    public async Task<IRecord> UpdateAsync(IRecord record, CancellationToken token = default)
    {
        using var timer = Time(nameof(UpdateAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        var result = await db.UpdateAsync(record, token);
        await SaveAsync(db, token);
        return result;
    }

    /// <inheritdoc/>
    public async Task<IEnumerable<IRecord>> UpdateAsync(IEnumerable<IRecord> records, CancellationToken token = default)
    {
        using var timer = Time(nameof(UpdateAsync), typeof(TRecord));
        using IDataSource db = OpenDataSource();
        await db.UpdateAsync(records, token);
        await SaveAsync(db, token);
        return records;
    }
    #endregion

    #region FileStore
    public virtual FileRecord Upload(FileRecord fileRecord)
    {
        using var timer = Time(nameof(Upload), typeof(FileRecord));
        using var fs = OpenFileStore();
        return fs.Upload(fileRecord);
    }
    public virtual FileRecord Download(Key id)
    {
        using var timer = Time(nameof(Download), typeof(FileRecord));
        using var fs = OpenFileStore();
        return fs.Download(id);
    }

    public virtual void DeleteFile(Key id)
    {
        using var timer = Time(nameof(DeleteFile), typeof(FileRecord));
        using var fs = OpenFileStore();
        fs.DeleteFile(id);
    }
    public FileRecord FetchFile(Key id)
    {
        using var timer = Time(nameof(FetchFile), typeof(FileRecord));
        using var fs = OpenFileStore();
        return (FileRecord)fs.Fetch(typeof(FileRecord),id);
    }
    public virtual FileRecord UpdateFile(FileRecord record, bool replaceExisting = true)
    {
        using var timer = Time(nameof(UpdateFile), typeof(FileRecord));
        using var fs = OpenFileStore();
        return fs.UpdateFile(record, replaceExisting);
    }

    public abstract IFileStore OpenFileStore();
    #endregion
}
