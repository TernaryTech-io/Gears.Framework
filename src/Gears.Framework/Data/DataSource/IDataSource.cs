namespace Gears.Data;

/// <summary>
/// The raw, strongly-typed CRUD operations a data source performs for records deriving from
/// <typeparamref name="TRecord"/> and keyed by <typeparamref name="TKey"/>.
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public interface IDataSource<TRecord, TKey> : IDataSource
    where TKey : class, IKey
    where TRecord : IRecord
{
    /// <summary>Inserts a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to insert.</param>
    /// <returns>The inserted record.</returns>
    T Insert<T>(T record) where T : class, TRecord;

    /// <summary>Inserts a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to insert.</param>
    /// <returns>The number of records inserted.</returns>
    int Insert<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <summary>Returns a queryable over all records of type <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    IQueryable<T> AsQueryable<T>() where T : class, TRecord;

    /// <summary>Runs a query returning a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="query">A function applying the query to <see cref="AsQueryable{T}"/>.</param>
    IEnumerable<T> Query<T>(Func<IQueryable<T>, IEnumerable<T>> query) where T : class, TRecord;

    /// <summary>Runs a query returning a single record, or <see langword="null"/>.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="query">A function applying the query to <see cref="AsQueryable{T}"/>.</param>
    T? Query<T>(Func<IQueryable<T>, T?> query) where T : class, TRecord;

    /// <summary>Deletes the record with the given key.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="id">The key of the record to delete.</param>
    void Delete<T>(TKey id) where T : class, TRecord;

    /// <summary>Deletes a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to delete.</param>
    void Delete<T>(T record) where T : class, TRecord;

    /// <summary>Deletes a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to delete.</param>
    void Delete<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <summary>Deletes the records with the given keys.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="ids">The keys of the records to delete.</param>
    void Delete<T>(IEnumerable<TKey> ids) where T : class, TRecord;

    /// <summary>Fetches the record with the given key.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="id">The key of the record to fetch.</param>
    /// <returns>The matching record.</returns>
    /// <exception cref="Exception">No record with the given key exists.</exception>
    T Fetch<T>(TKey id) where T : class, TRecord;

    /// <summary>Inserts the record if it is new, otherwise updates it.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to insert or update.</param>
    /// <returns>The inserted or updated record.</returns>
    T Upsert<T>(T record) where T : class, TRecord;

    /// <summary>Inserts each record if it is new, otherwise updates it.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to insert or update.</param>
    /// <returns>The number of records affected.</returns>
    int Upsert<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <summary>Updates a record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="record">The record to update.</param>
    /// <returns>The updated record.</returns>
    T Update<T>(T record) where T : class, TRecord;

    /// <summary>Updates a set of records.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="records">The records to update.</param>
    /// <returns>The number of records updated.</returns>
    int Update<T>(IEnumerable<T> records) where T : class, TRecord;

    /// <inheritdoc cref="Insert{T}(T)"/>
    /// <param name="record">The record to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> InsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Insert{T}(IEnumerable{T})"/>
    /// <param name="records">The records to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Query{T}(Func{IQueryable{T}, IEnumerable{T}})"/>
    Task<IEnumerable<T>> QueryAsync<T>(Func<IQueryable<T>, Task<IEnumerable<T>>> query) where T : class, TRecord;

    /// <inheritdoc cref="Query{T}(Func{IQueryable{T}, T})"/>
    /// <param name="query">A function applying the query to <see cref="AsQueryable{T}"/>.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T?> QueryAsync<T>(Func<IQueryable<T>, Task<T?>> query, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Fetch{T}(TKey)"/>
    /// <param name="id">The key of the record to fetch.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> FetchAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(TKey)"/>
    /// <param name="id">The key of the record to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(T)"/>
    /// <param name="record">The record to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(IEnumerable{T})"/>
    /// <param name="records">The records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Delete{T}(IEnumerable{TKey})"/>
    /// <param name="ids">The keys of the records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Upsert{T}(T)"/>
    /// <param name="record">The record to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> UpsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Upsert{T}(IEnumerable{T})"/>
    /// <param name="records">The records to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(T)"/>
    /// <param name="record">The record to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<T> UpdateAsync<T>(T record, CancellationToken token = default) where T : class, TRecord;

    /// <inheritdoc cref="Update{T}(IEnumerable{T})"/>
    /// <param name="records">The records to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord;
}

/// <summary>
/// The non-generic surface of a data source. Each operation dispatches to the strongly-typed
/// <see cref="IDataSource{TRecord, TKey}"/> overload matching the record's runtime type, so
/// callers can work with records whose concrete type is only known at runtime.
/// </summary>
public interface IDataSource : IDisposable
{
    /// <summary>Whether the data source is read-only (see <see cref="ReadOnlyAccessAttribute"/>).</summary>
    bool ReadOnly { get; }

    /// <summary>The provider this data source implements.</summary>
    DataSourceProvider ProviderType { get; }

    /// <summary>Tests whether the underlying source can be reached.</summary>
    /// <returns><see langword="true"/> if a connection could be made.</returns>
    bool TestConnection();

    /// <inheritdoc cref="TestConnection"/>
    /// <param name="token">A token to cancel the operation.</param>
    Task<bool> TestConnectionAsync(CancellationToken token = default);

    /// <summary>Inserts a record.</summary>
    /// <param name="record">The record to insert.</param>
    /// <returns>The inserted record.</returns>
    IRecord Insert(IRecord record);

    /// <summary>Inserts a set of records, which may be of mixed runtime types.</summary>
    /// <param name="records">The records to insert.</param>
    /// <returns>The number of records inserted.</returns>
    int Insert(IEnumerable<IRecord> records);

    /// <summary>Deletes the record of the given type with the given key.</summary>
    /// <param name="typofRecord">The concrete record type.</param>
    /// <param name="id">The key of the record to delete.</param>
    void Delete(Type typofRecord, IKey id);

    /// <summary>Deletes a record.</summary>
    /// <param name="record">The record to delete.</param>
    void Delete(IRecord record);

    /// <summary>Deletes a set of records, which may be of mixed runtime types.</summary>
    /// <param name="records">The records to delete.</param>
    void Delete(IEnumerable<IRecord> records);

    /// <summary>Deletes the records of the given type with the given keys.</summary>
    /// <param name="typofRecord">The concrete record type.</param>
    /// <param name="ids">The keys of the records to delete.</param>
    void Delete(Type typofRecord, IEnumerable<IKey> ids);

    /// <summary>Fetches the record of the given type with the given key.</summary>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="id">The key of the record to fetch.</param>
    IRecord Fetch(Type typeOfRecord, IKey id);

    /// <summary>Fetches the records of the given type with the given keys.</summary>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="ids">The keys of the records to fetch.</param>
    IEnumerable<IRecord> Fetch(Type typeOfRecord, IEnumerable<IKey> ids);

    /// <summary>Inserts the record if it is new, otherwise updates it.</summary>
    /// <param name="record">The record to insert or update.</param>
    IRecord Upsert(IRecord record);

    /// <summary>Inserts each record if it is new, otherwise updates it.</summary>
    /// <param name="records">The records to insert or update, which may be of mixed runtime types.</param>
    /// <returns>The number of records affected.</returns>
    int Upsert(IEnumerable<IRecord> records);

    /// <summary>Updates a record.</summary>
    /// <param name="record">The record to update.</param>
    IRecord Update(IRecord record);

    /// <summary>Updates a set of records, which may be of mixed runtime types.</summary>
    /// <param name="records">The records to update.</param>
    /// <returns>The number of records updated.</returns>
    int Update(IEnumerable<IRecord> records);

    /// <inheritdoc cref="Insert(IRecord)"/>
    /// <param name="record">The record to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IRecord> InsertAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Insert(IEnumerable{IRecord})"/>
    /// <param name="records">The records to insert.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> InsertAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="Fetch(Type, IKey)"/>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="id">The key of the record to fetch.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IRecord> FetchAsync(Type typeOfRecord, IKey id, CancellationToken token = default);

    /// <inheritdoc cref="Fetch(Type, IEnumerable{IKey})"/>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="ids">The keys of the records to fetch.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IEnumerable<IRecord>> FetchAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default);

    /// <inheritdoc cref="Delete(Type, IKey)"/>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="id">The key of the record to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync(Type typeOfRecord, IKey id, CancellationToken token = default);

    /// <inheritdoc cref="Delete(IEnumerable{IRecord})"/>
    /// <param name="records">The records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="Delete(Type, IEnumerable{IKey})"/>
    /// <param name="typeOfRecord">The concrete record type.</param>
    /// <param name="ids">The keys of the records to delete.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync(Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token = default);

    /// <inheritdoc cref="Upsert(IRecord)"/>
    /// <param name="record">The record to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IRecord> UpsertAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Upsert(IEnumerable{IRecord})"/>
    /// <param name="records">The records to insert or update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> UpsertAsync(IEnumerable<IRecord> records, CancellationToken token = default);

    /// <inheritdoc cref="Update(IRecord)"/>
    /// <param name="record">The record to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<IRecord> UpdateAsync(IRecord record, CancellationToken token = default);

    /// <inheritdoc cref="Update(IEnumerable{IRecord})"/>
    /// <param name="records">The records to update.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<int> UpdateAsync(IEnumerable<IRecord> records, CancellationToken token = default);    
}
