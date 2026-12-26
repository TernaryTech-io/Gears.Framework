using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using System.Reflection;

namespace Gears.Data;

public abstract partial class EFCoreDataSource<TData, TRecord, TKey> : DbContext, IDatabaseSource<TRecord, TKey>
    where TData : DbContext, IDatabaseSource<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    // Writes are tracked on the context and persisted when it is saved or disposed
    // (see Dispose), so most operations below don't call SaveChanges themselves.

    /// <inheritdoc/>
    public IEnumerable<T> Query<T>(Func<IQueryable<T>, IEnumerable<T>> query) where T : class, TRecord
        => query(AsQueryable<T>());

    /// <inheritdoc/>
    public T? Query<T>(Func<IQueryable<T>, T?> query) where T : class, TRecord
        => query(AsQueryable<T>());
    
    /// <summary>
    /// Tracks the record as added when it has no key yet, otherwise as modified.
    /// </summary>
    /// <remarks>
    /// A new record is <em>attached</em> rather than added: it and every reachable entity without
    /// a key become Added, while reachable entities that already have a key (e.g. a parent loaded
    /// in another context) are tracked as Unchanged references instead of being inserted again.
    /// An existing record is updated with EF's graph rules: keyed entities are Modified,
    /// unkeyed ones Added.
    /// </remarks>
    internal EntityEntry<T> TryAdd<T>(T record) where T : class, TRecord
    {
        var entry = record.IdIsNull()
            ? Set<T>().Attach(record)
            : Set<T>().Update(record);
        if (Logger.IsEnabled(LogLevel.Trace))
            Logger.LogTrace("Tracking {RecordType} {Id} as {State} ({Tracked} entities tracked).",
                typeof(T).Name, record.Id, entry.State, ChangeTracker.Entries().Count());
        return entry;
    }

    /// <inheritdoc cref="TryAdd{T}(T)"/>
    internal ValueTask<EntityEntry<T>> TryAddAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
        => ValueTask.FromResult(TryAdd(record));

    /// <summary>
    /// Tracks each record as added when it has no key yet, otherwise as modified (with the same
    /// graph rules as <see cref="TryAdd{T}(T)"/>).
    /// </summary>
    /// <returns>The number of records tracked.</returns>
    internal int TryAdd<T>(IEnumerable<T> records) where T : class, TRecord
    {
        foreach (var group in records.GroupBy(r => r.IdIsNull()))
        {
            if (group.Key)
                base.AttachRange(group.ToArray());
            else
                base.UpdateRange(group.ToArray());
            Logger.LogTrace("Tracking {Count} {RecordType} records as {State}.", group.Count(), typeof(T).Name, group.Key ? "new" : "existing");
        }
        return records.Count();
    }

    /// <inheritdoc cref="TryAdd{T}(IEnumerable{T})"/>
    internal ValueTask<int> TryAddAsync<T>(IEnumerable<T> records) where T : class, TRecord
        => ValueTask.FromResult(TryAdd(records));

    /// <summary>
    /// Writes an <see cref="ExternalRecord"/> as <paramref name="write"/> says. Its key is its own
    /// columns, often given by the application, so "has a key" can't mean "exists" as it does for
    /// a <see cref="Key"/>: an insert adds it, an update updates it, and an upsert looks for it.
    /// </summary>
    /// <exception cref="ReadOnlyDataSourceException">The record type has no key (a view).</exception>
    private EntityEntry<T> WriteExternal<T>(T record, ExternalWrite write) where T : class, TRecord
    {
        var type = record.GetType();
        if (ExternalKeys.IsKeyless(type))
            throw new ReadOnlyDataSourceException($"{type.Name} has no key, so it can only be read.");
        EntityEntry<T> entry;
        if (write == ExternalWrite.Insert || (write == ExternalWrite.Upsert && record.IdIsNull()))
            entry = Set<T>().Add(record);
        else if (write == ExternalWrite.Update && !Embeds(type))
            entry = Set<T>().Update(record);
        else
        {
            // An upsert, or an update of a record that embeds documents: EF keys embedded
            // elements by values it doesn't store (their place in an array), which a record
            // read by another call doesn't carry, so the stored record takes its values.
            var existing = Find<T>(ExternalKeys.Values(type, record.Id));
            if (existing is null && write == ExternalWrite.Update)
                throw new RecordNotFoundException(type, record.Id);
            if (existing is null)
                entry = Set<T>().Add(record);
            else if (ReferenceEquals(existing, record))
                entry = Entry(existing);
            else
            {
                entry = Entry(existing);
                CopyInto(entry, record);
            }
        }
        if (Logger.IsEnabled(LogLevel.Trace))
            Logger.LogTrace("Tracking {RecordType} {Id} as {State}.", type.Name, record.Id, entry.State);
        return entry;
    }

    /// <summary>Whether a record type embeds documents or owned types (<see cref="DbOwnsOneAttribute"/>, <see cref="DbOwnsManyAttribute"/>).</summary>
    private static bool Embeds(Type type)
        => type.GetProperties().Any(p => p.GetCustomAttribute<DbOwnsOneAttribute>() != null || p.GetCustomAttribute<DbOwnsManyAttribute>() != null);

    /// <summary>
    /// Sets a tracked record's values from <paramref name="source"/>: its own, then each embedded
    /// one's the same way (so what an embedded document holds beyond its model stays where the
    /// store keeps it), and embedded lists replaced whole.
    /// </summary>
    private static void CopyInto(EntityEntry entry, object source)
    {
        entry.CurrentValues.SetValues(source);
        foreach (var property in source.GetType().GetProperties())
        {
            if (property.GetCustomAttribute<DbOwnsOneAttribute>() != null)
            {
                var value = property.GetValue(source);
                var reference = entry.Reference(property.Name);
                if (value is null || reference.TargetEntry is null)
                    reference.CurrentValue = value;
                else
                    CopyInto(reference.TargetEntry, value);
            }
            else if (property.GetCustomAttribute<DbOwnsManyAttribute>() != null)
                entry.Collection(property.Name).CurrentValue = (System.Collections.IEnumerable?)property.GetValue(source);
        }
    }

    /// <summary>What a write means for an <see cref="ExternalRecord"/>.</summary>
    private enum ExternalWrite { Insert, Update, Upsert }

    /// <summary>Tracks the record for <paramref name="write"/>: a <see cref="Key"/>ed record by <see cref="TryAdd{T}(T)"/>, an external one by its own key.</summary>
    /// <exception cref="ReadOnlyDataSourceException">The data source is read-only.</exception>
    private EntityEntry<T> Write<T>(T record, ExternalWrite write) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this, write.ToString());
        if (record is ExternalRecord)
            return WriteExternal(record, write);
        return KeyedByCaller(record.GetType()) ? WriteKeyed(record, write) : TryAdd(record);
    }

    /// <summary>
    /// Whether records of the type are keyed by their caller, so a key doesn't mean the record
    /// exists: a file type's records are keyed by their files' ids (<see cref="DbFileTypeAttribute"/>).
    /// </summary>
    private static bool KeyedByCaller(Type type) => type.IsDefined(typeof(DbFileTypeAttribute), inherit: false);

    /// <summary>A record keyed by its caller: an insert adds it, an update updates it, and an upsert looks for it first.</summary>
    private EntityEntry<T> WriteKeyed<T>(T record, ExternalWrite write) where T : class, TRecord
    {
        if (record.IdIsNull())
            return TryAdd(record);
        return write switch
        {
            ExternalWrite.Insert => Set<T>().Add(record),
            ExternalWrite.Update => Set<T>().Update(record),
            _ => Set<T>().AsNoTracking().Any(r => r.Id == record.Id) ? Set<T>().Update(record) : Set<T>().Add(record)
        };
    }

    /// <inheritdoc cref="Write{T}(T, ExternalWrite)"/>
    private int Write<T>(IEnumerable<T> records, ExternalWrite write) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this, write.ToString());
        var list = records as IReadOnlyCollection<T> ?? [.. records];
        if (!list.Any(r => r is ExternalRecord || KeyedByCaller(r.GetType())))
            return TryAdd(list);
        foreach (var record in list)
            Write(record, write);
        return list.Count;
    }

    /// <summary>The values EF's <c>Find</c> takes for <paramref name="id"/>: an external record's key columns, otherwise the Key itself.</summary>
    private static object[] KeyValues<T>(TKey id)
        => ExternalKeys.IsExternal(typeof(T)) ? ExternalKeys.Values(typeof(T), id) : [id];

    /// <summary>An external record by its key, or <see langword="null"/>.</summary>
    /// <exception cref="ReadOnlyDataSourceException">The record type has no key, so it can't be found by one.</exception>
    private T? FindExternal<T>(TKey id) where T : class, TRecord
    {
        ThrowIfKeyless<T>();
        return Find<T>(ExternalKeys.Values(typeof(T), id));
    }

    private static void ThrowIfKeyless<T>()
    {
        if (ExternalKeys.IsExternal(typeof(T)) && ExternalKeys.IsKeyless(typeof(T)))
            throw new ReadOnlyDataSourceException($"{typeof(T).Name} has no key, so it can't be fetched or written by key.");
    }

    /// <inheritdoc/>
    public virtual T Insert<T>(T record) where T : class, TRecord
        => Write(record, ExternalWrite.Insert).Entity;

    /// <inheritdoc/>
    public virtual int Insert<T>(IEnumerable<T> records) where T : class, TRecord
        => Write(records, ExternalWrite.Insert);

    /// <inheritdoc/>
    public virtual IQueryable<T> AsQueryable<T>() where T : class, TRecord
        => Set<T>().AsQueryable();

    /// <inheritdoc/>
    public virtual void Delete<T>(TKey id) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        var entity = ExternalKeys.IsExternal(typeof(T))
            ? FindExternal<T>(id) ?? throw new RecordNotFoundException(typeof(T), id)
            : Set<T>().AsQueryable().First(r => r.Id == id);
        Set<T>().Remove(entity);
        Logger.LogTrace("Deleting {RecordType} {Id}.", typeof(T).Name, id);
        //SaveChanges();
    }

    /// <inheritdoc/>
    public virtual void Delete<T>(IEnumerable<TKey> ids) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        List<T> records = [];
        foreach (var id in ids)
        {
            var entity = ExternalKeys.IsExternal(typeof(T))
                ? FindExternal<T>(id)
                : Set<T>().AsQueryable().FirstOrDefault(r => r.Id == id);
            if (entity != null)
                records.Add(entity);
        }
        Set<T>().RemoveRange(records);
        //SaveChanges();
    }

    /// <inheritdoc/>
    public virtual void Delete<T>(T record) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        ThrowIfKeyless<T>();
        Set<T>().Remove(record);
        //SaveChanges();
    }

    /// <inheritdoc/>
    public virtual void Delete<T>(IEnumerable<T> records) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        ThrowIfKeyless<T>();
        Set<T>().RemoveRange(records);
        //SaveChanges();
    }

    /// <inheritdoc/>
    public virtual T Fetch<T>(TKey id) where T : class, TRecord
        => (ExternalKeys.IsExternal(typeof(T)) ? FindExternal<T>(id) : Find<T>(id))
            ?? throw new RecordNotFoundException(typeof(T), id);

    /// <inheritdoc/>
    public virtual T Upsert<T>(T record) where T : class, TRecord
        => Write(record, ExternalWrite.Upsert).Entity;

    /// <inheritdoc/>
    public virtual int Upsert<T>(IEnumerable<T> records) where T : class, TRecord
        => Write(records, ExternalWrite.Upsert);

    /// <inheritdoc/>
    public virtual new T Update<T>(T record) where T : class, TRecord
        => Write(record, ExternalWrite.Update).Entity;

    /// <inheritdoc/>
    public virtual int Update<T>(IEnumerable<T> records) where T : class, TRecord
        => Write(records, ExternalWrite.Update);

    /// <inheritdoc/>
    public Task<IEnumerable<T>> QueryAsync<T>(Func<IQueryable<T>, Task<IEnumerable<T>>> query) where T : class, TRecord
        => query(AsQueryable<T>());

    /// <inheritdoc/>
    public Task<T?> QueryAsync<T>(Func<IQueryable<T>, Task<T?>> query, CancellationToken token = default) where T : class, TRecord
        => query(AsQueryable<T>());

    /// <inheritdoc/>
    public virtual async Task<T> InsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
    {
        var result = Write(record, ExternalWrite.Insert);
        await SaveChangesAsync(token);
        return result.Entity;
    }

    /// <inheritdoc/>
    public virtual Task<int> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
        => Task.FromResult(Write(records, ExternalWrite.Insert));

    /// <inheritdoc/>
    public virtual async Task DeleteAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        T entity;
        if (ExternalKeys.IsExternal(typeof(T)))
        {
            ThrowIfKeyless<T>();
            entity = await FindAsync<T>(ExternalKeys.Values(typeof(T), id), token)
                ?? throw new RecordNotFoundException(typeof(T), id);
        }
        else
            entity = await Set<T>().AsQueryable().FirstAsync(r => r.Id == id, token);
        Set<T>().Remove(entity);
        Logger.LogTrace("Deleting {RecordType} {Id}.", typeof(T).Name, id);
    }

    /// <inheritdoc/>
    public virtual Task DeleteAsync<T>(IEnumerable<TKey> ids, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Delete<T>(ids), token);

    /// <inheritdoc/>
    public virtual Task DeleteAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Delete(record), token);

    /// <inheritdoc/>
    public virtual Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Delete(records), token);

    /// <inheritdoc/>
    public virtual async Task<T> FetchAsync<T>(TKey id, CancellationToken token = default) where T : class, TRecord
    {
        ThrowIfKeyless<T>();
        return await FindAsync<T>(KeyValues<T>(id), token)
            ?? throw new RecordNotFoundException(typeof(T), id);
    }

    /// <inheritdoc/>
    public virtual Task<T> UpsertAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Upsert(record), token);

    /// <inheritdoc/>
    public virtual Task<int> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Upsert(records), token);

    /// <inheritdoc/>
    public virtual Task<T> UpdateAsync<T>(T record, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Update(record), token);

    /// <inheritdoc/>
    public virtual Task<int> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default) where T : class, TRecord
        => Task.Run(() => Update(records), token);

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
