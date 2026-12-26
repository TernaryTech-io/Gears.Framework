using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// The service layer application code injects to work with records deriving from
/// <typeparamref name="TRecord"/>. Each operation opens its own data source instance, performs
/// the work and disposes it (which, for EF Core sources, saves pending changes).
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by this provider.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public interface IDataSourceProvider<TRecord, TKey> : IDataSourceProvider
    where TRecord : IRecord
    where TKey : class, IKey
{
    /// <summary>Fetches the record with the given key.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="id">The key of the record to fetch.</param>
    T Fetch<T>(TKey id) where T : class, TRecord;

    /// <summary>Fetches the records with the given keys.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="ids">The keys of the records to fetch.</param>
    IEnumerable<T> Fetch<T>(IEnumerable<TKey> ids) where T : class, TRecord;

    /// <inheritdoc cref="Fetch{T}(TKey)"/>
    /// <param name="id">The key of the record to fetch.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> FetchAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Fetch{T}(IEnumerable{TKey})"/>
    /// <param name="ids">The keys of the records to fetch.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> FetchAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord;

    /// <summary>Finds a single record by applying <paramref name="predicate"/> to the record set.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="predicate">A function selecting the record from the queryable record set.</param>
    /// <returns>The record found, or <see langword="null"/>.</returns>
    T? Find<T>(Func<IQueryable<T>, T?> predicate) where T : class, TRecord;

    /// <summary>Finds a set of records by applying <paramref name="predicate"/> to the record set.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="predicate">A function selecting records from the queryable record set.</param>
    /// <returns>The records found, materialized before the data source is disposed.</returns>
    IEnumerable<T> Find<T>(Func<IQueryable<T>, IEnumerable<T>> predicate) where T : class, TRecord;

    /// <inheritdoc cref="Find{T}(Func{IQueryable{T}, T})"/>
    /// <param name="predicate">A function selecting the record from the queryable record set.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T?> FindAsync<T>(Func<IQueryable<T>, CancellationToken, Task<T?>> predicate, CancellationToken token = default) where T : class, TRecord;

    /// <summary>Finds a set of records by applying <paramref name="predicate"/> to the record set.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="predicate">A function selecting records from the queryable record set.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> FindAsync<T>(Func<IQueryable<T>, CancellationToken, Task<IEnumerable<T>>> predicate, CancellationToken token = default) where T : class, TRecord;

    /// <summary>Inserts a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to insert.</param>
    /// <returns>The inserted record, with its key populated.</returns>
    T Insert<T>(T record) where T : class, TRecord;

    /// <summary>Inserts a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to insert.</param>
    IEnumerable<T> Insert<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <summary>Creates a new record, populates it with <paramref name="insertAction"/>, and inserts it.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="insertAction">Populates the new record.</param>
    /// <returns>The inserted record.</returns>
    T Insert<T>(Action<T> insertAction) where T : class, TRecord, new();

    /// <inheritdoc cref="Insert{T}(T)"/>
    /// <param name="record">The record to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> InsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Insert{T}(IEnumerable{T})"/>
    /// <param name="records">The records to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Insert{T}(Action{T})"/>
    /// <param name="insertAction">Populates the new record.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> InsertAsync<T>(Action<T, CancellationToken> insertAction, CancellationToken token = default) where T : class, TRecord, new();

    /// <summary>Updates a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to update.</param>
    T Update<T>(T record) where T : class, TRecord;

    /// <summary>Updates a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to update.</param>
    IEnumerable<T> Update<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <summary>
    /// Updates a record in place: <paramref name="predicate"/> selects and modifies a record from
    /// the record set; the returned records are saved (when the data source is disposed for EF
    /// sources, which track changes, or written back with <c>Update</c> for others).
    /// </summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="predicate">A function selecting and modifying the record.</param>
    T Update<T>(Func<IQueryable<T>, T> predicate) where T : class, TRecord;

    /// <summary>
    /// Updates records in place: <paramref name="predicate"/> selects and modifies records from
    /// the record set; the returned records are saved (when the data source is disposed for EF
    /// sources, which track changes, or written back with <c>Update</c> for others).
    /// </summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="predicate">A function selecting and modifying the records.</param>
    IEnumerable<T> Update<T>(Func<IQueryable<T>, IEnumerable<T>> predicate) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(T)"/>
    /// <param name="record">The record to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> UpdateAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(IEnumerable{T})"/>
    /// <param name="records">The records to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(Func{IQueryable{T}, T})"/>
    /// <param name="predicate">A function selecting and modifying the record.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> UpdateAsync<T>(Func<IQueryable<T>, CancellationToken, Task<T>> predicate, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(Func{IQueryable{T}, IEnumerable{T}})"/>
    /// <param name="predicate">A function selecting and modifying the records.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> UpdateAsync<T>(Func<IQueryable<T>, CancellationToken, Task<IEnumerable<T>>> predicate, CancellationToken token = default) where T : class, TRecord;

    /// <summary>Inserts the record if it is new, otherwise updates it.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to insert or update.</param>
    T Upsert<T>(T record) where T : class, TRecord;

    /// <summary>Inserts each record if it is new, otherwise updates it.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to insert or update.</param>
    IEnumerable<T> Upsert<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <inheritdoc cref="Upsert{T}(T)"/>
    /// <param name="record">The record to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> UpsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Upsert{T}(IEnumerable{T})"/>
    /// <param name="records">The records to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<T>> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <summary>Deletes the record with the given key.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="id">The key of the record to delete.</param>
    void Delete<T>(TKey id) where T : class, TRecord;

    /// <summary>Deletes a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to delete.</param>
    void Delete<T>(T record) where T : class, TRecord;

    /// <summary>
    /// Deletes records by running <paramref name="action"/> against the record set and the open
    /// data source.
    /// </summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="action">Selects and deletes records using the data source.</param>
    void Delete<T>(Action<IQueryable<T>, IDataSource<TRecord, TKey>> action) where T : class, TRecord;

    /// <summary>Deletes the records with the given keys.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="ids">The keys of the records to delete.</param>
    void Delete<T>(IEnumerable<TKey> ids) where T : class, TRecord;

    /// <summary>Deletes a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to delete.</param>
    void Delete<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(TKey)"/>
    /// <param name="id">The key of the record to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(T)"/>
    /// <param name="record">The record to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(Action{IQueryable{T}, IDataSource{TRecord, TKey}})"/>
    /// <param name="action">Selects and deletes records using the data source.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(Action<IQueryable<T>, IDataSource<TRecord, TKey>> action, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(IEnumerable{TKey})"/>
    /// <param name="ids">The keys of the records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(IEnumerable{T})"/>
    /// <param name="records">The records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;    
}

/// <summary>
/// The non-generic surface of a data source provider, for callers working with records whose
/// concrete type is only known at runtime.
/// </summary>
public interface IDataSourceProvider
{
    /// <summary>The factory used to open data source instances.</summary>
    IDataSourceFactory ProviderFactory { get; }

    /// <summary>The logger used by the provider.</summary>
    ILogger Logger { get; }

    /// <summary>Opens a new data source instance. The caller owns (and must dispose) it.</summary>
    IDataSource OpenDataSource();

    /// <inheritdoc cref="IDataSource.Insert(IRecord)"/>
    IRecord Insert(IRecord record);

    /// <summary>Inserts a set of records, which may be of mixed runtime types.</summary>
    /// <param name="records">The records to insert.</param>
    IEnumerable<IRecord> Insert(IEnumerable<IRecord> records);

    /// <inheritdoc cref="IDataSource.Delete(Type, IKey)"/>
    void Delete(Type typofRecord, IKey id);

    /// <inheritdoc cref="IDataSource.Delete(IRecord)"/>
    void Delete(IRecord record);

    /// <inheritdoc cref="IDataSource.Delete(IEnumerable{IRecord})"/>
    void Delete(IEnumerable<IRecord> records);

    /// <inheritdoc cref="IDataSource.Delete(Type, IEnumerable{IKey})"/>
    void Delete(Type typeOfRecord, IEnumerable<IKey> ids);

    /// <inheritdoc cref="IDataSource.Fetch(Type, IKey)"/>
    IRecord Fetch(Type typeOfRecord, IKey id);

    /// <inheritdoc cref="IDataSource.Fetch(Type, IEnumerable{IKey})"/>
    IEnumerable<IRecord> Fetch(Type typeOfRecord, IEnumerable<IKey> ids);

    /// <inheritdoc cref="IDataSource.Upsert(IRecord)"/>
    IRecord Upsert(IRecord record);

    /// <summary>Inserts each record if it is new, otherwise updates it.</summary>
    /// <param name="records">The records to insert or update, which may be of mixed runtime types.</param>
    IEnumerable<IRecord> Upsert(IEnumerable<IRecord> records);

    /// <inheritdoc cref="IDataSource.Update(IRecord)"/>
    IRecord Update(IRecord record);

    /// <summary>Updates a set of records, which may be of mixed runtime types.</summary>
    /// <param name="records">The records to update.</param>
    IEnumerable<IRecord> Update(IEnumerable<IRecord> records);

    /// <summary>
    /// Opens a data source, runs <paramref name="action"/> against it, then disposes it (which,
    /// for EF Core sources, saves pending changes).
    /// </summary>
    /// <typeparam name="TSource">The data source type the action expects.</typeparam>
    /// <param name="action">The work to perform.</param>
    void Execute<TSource>(Action<TSource> action) where TSource : class, IDataSource;

    /// <inheritdoc cref="IDataSource.InsertAsync(IRecord, CancellationToken)"/>
    Task<IRecord> InsertAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Insert(IEnumerable{IRecord})"/>
    /// <param name="records">The records to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<IRecord>> InsertAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.FetchAsync(Type, IKey, CancellationToken)"/>
    Task<IRecord> FetchAsync(Type typeOfRecord, IKey id, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.FetchAsync(Type, IEnumerable{IKey}, CancellationToken)"/>
    Task<IEnumerable<IRecord>> FetchAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.DeleteAsync(Type, IKey, CancellationToken)"/>
    Task DeleteAsync(Type typeOfRecord, IKey id, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.DeleteAsync(IEnumerable{IRecord}, CancellationToken)"/>
    Task DeleteAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.DeleteAsync(Type, IEnumerable{IKey}, CancellationToken)"/>
    Task DeleteAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.UpsertAsync(IRecord, CancellationToken)"/>
    Task<IRecord> UpsertAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Upsert(IEnumerable{IRecord})"/>
    /// <param name="records">The records to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<IRecord>> UpsertAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="IDataSource.UpdateAsync(IRecord, CancellationToken)"/>
    Task<IRecord> UpdateAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Update(IEnumerable{IRecord})"/>
    /// <param name="records">The records to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<IRecord>> UpdateAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="Execute{TSource}(Action{TSource})"/>
    Task ExecuteAsync<TSource>(Action<TSource> action) where TSource : class, IDataSource
        => Task.Run(() => Execute(action));
    FileRecord Upload(FileRecord fileRecord);
    FileRecord Download(Key id);
    void DeleteFile(Key id);
    FileRecord FetchFile(Key id);
    FileRecord UpdateFile(FileRecord record, bool replaceExisting = true);
    public virtual Task<FileRecord> UploadAsync(FileRecord fileRecord, CancellationToken token = default)
        => Task.Run(() => Upload(fileRecord), token);
    public virtual Task<FileRecord> DownloadAsync(Key id, CancellationToken token = default)
        => Task.Run(() => Download(id), token);
    public virtual Task DeleteFileAsysnc(Key id, CancellationToken token = default)
            => Task.Run(() => DeleteFile(id), token);
    public virtual Task<FileRecord> FetchFileAsync(Key id, CancellationToken token = default)
        => Task.Run(() => FetchFile(id), token);
    public virtual Task<FileRecord> UpdateFileAsync(FileRecord fileRecord, bool replaceExisting = true, CancellationToken token = default)
        => Task.Run(() => UpdateFile(fileRecord, replaceExisting), token);
    IFileStore OpenFileStore();
}

/// <summary>
/// The access a data source allows.
/// </summary>
public enum DataAccessType
{
    /// <summary>Records can only be read.</summary>
    ReadOnly,
    /// <summary>Records can be read and written.</summary>
    ReadWrite
}
