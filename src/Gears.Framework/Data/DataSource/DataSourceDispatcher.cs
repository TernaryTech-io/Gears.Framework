using System.Collections.Concurrent;
using System.Reflection;

namespace Gears.Data;

/// <summary>
/// Implements the non-generic <see cref="IDataSource"/> operations on top of an
/// <see cref="IDataSource{TRecord, TKey}"/> by dispatching each call, via reflection, to the
/// generic overload closed over the record's runtime type. Shared by <see cref="DataSource{TRecord, TKey}"/>
/// and <see cref="EFCoreDataSource{TData, TRecord, TKey}"/>, which can't share a base class.
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by the data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
internal static class DataSourceDispatcher<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    /// <summary>What the first parameter of a generic overload takes; used to pick between overloads sharing a name.</summary>
    private enum ParameterShape { Record, Records, Key, Keys }

    private static readonly ConcurrentDictionary<(string Name, ParameterShape Shape, Type RecordType), MethodInfo> _genericMethods = new();

    #region Synchronous
    public static IRecord Insert(IDataSource<TRecord, TKey> source, IRecord record)
        => (IRecord)InvokeGeneric(source, nameof(Insert), ParameterShape.Record, record.GetType(), record)!;

    public static int Insert(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records)
        => GroupByType(records).Sum(g => (int)InvokeGeneric(source, nameof(Insert), ParameterShape.Records, g.Type, g.Records)!);

    public static IRecord Fetch(IDataSource<TRecord, TKey> source, Type typeOfRecord, IKey id)
        => (IRecord)InvokeGeneric(source, nameof(Fetch), ParameterShape.Key, typeOfRecord, ToKey(id))!;

    public static IEnumerable<IRecord> Fetch(IDataSource<TRecord, TKey> source, Type typeOfRecord, IEnumerable<IKey> ids)
        // There is no multi-key generic Fetch overload, so fetch one key at a time.
        => ids.Select(id => Fetch(source, typeOfRecord, id)).ToList();

    public static void Delete(IDataSource<TRecord, TKey> source, Type typeOfRecord, IKey id)
        => InvokeGeneric(source, nameof(Delete), ParameterShape.Key, typeOfRecord, ToKey(id));

    public static void Delete(IDataSource<TRecord, TKey> source, IRecord record)
        => InvokeGeneric(source, nameof(Delete), ParameterShape.Record, record.GetType(), record);

    public static void Delete(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records)
    {
        foreach (var group in GroupByType(records))
            InvokeGeneric(source, nameof(Delete), ParameterShape.Records, group.Type, group.Records);
    }

    public static void Delete(IDataSource<TRecord, TKey> source, Type typeOfRecord, IEnumerable<IKey> ids)
        // Cast to object: a lone TKey[] would otherwise bind (via array covariance) as the params array itself.
        => InvokeGeneric(source, nameof(Delete), ParameterShape.Keys, typeOfRecord, (object)ToKeys(ids));

    public static IRecord Upsert(IDataSource<TRecord, TKey> source, IRecord record)
        => (IRecord)InvokeGeneric(source, nameof(Upsert), ParameterShape.Record, record.GetType(), record)!;

    public static int Upsert(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records)
        => GroupByType(records).Sum(g => (int)InvokeGeneric(source, nameof(Upsert), ParameterShape.Records, g.Type, g.Records)!);

    public static IRecord Update(IDataSource<TRecord, TKey> source, IRecord record)
        => (IRecord)InvokeGeneric(source, nameof(Update), ParameterShape.Record, record.GetType(), record)!;

    public static int Update(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records)
        => GroupByType(records).Sum(g => (int)InvokeGeneric(source, nameof(Update), ParameterShape.Records, g.Type, g.Records)!);
    #endregion

    #region Asynchronous
    public static Task<IRecord> InsertAsync(IDataSource<TRecord, TKey> source, IRecord record, CancellationToken token)
        => AwaitResult<IRecord>(InvokeGeneric(source, nameof(InsertAsync), ParameterShape.Record, record.GetType(), record, token));

    public static Task<int> InsertAsync(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records, CancellationToken token)
        => SumGroupsAsync(source, nameof(InsertAsync), records, token);

    public static Task<IRecord> FetchAsync(IDataSource<TRecord, TKey> source, Type typeOfRecord, IKey id, CancellationToken token)
        => AwaitResult<IRecord>(InvokeGeneric(source, nameof(FetchAsync), ParameterShape.Key, typeOfRecord, ToKey(id), token));

    public static async Task<IEnumerable<IRecord>> FetchAsync(IDataSource<TRecord, TKey> source, Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token)
    {
        // There is no multi-key generic FetchAsync overload, so fetch one key at a time.
        // Sequential on purpose: providers like EF Core don't allow concurrent operations on one context.
        List<IRecord> records = [];
        foreach (var id in ids)
            records.Add(await FetchAsync(source, typeOfRecord, id, token).ConfigureAwait(false));
        return records;
    }

    public static Task DeleteAsync(IDataSource<TRecord, TKey> source, Type typeOfRecord, IKey id, CancellationToken token)
        => (Task)InvokeGeneric(source, nameof(DeleteAsync), ParameterShape.Key, typeOfRecord, ToKey(id), token)!;

    public static async Task DeleteAsync(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records, CancellationToken token)
    {
        // Sequential on purpose: providers like EF Core don't allow concurrent operations on one context.
        foreach (var group in GroupByType(records))
            await ((Task)InvokeGeneric(source, nameof(DeleteAsync), ParameterShape.Records, group.Type, group.Records, token)!).ConfigureAwait(false);
    }

    public static Task DeleteAsync(IDataSource<TRecord, TKey> source, Type typeOfRecord, IEnumerable<IKey> ids, CancellationToken token)
        => (Task)InvokeGeneric(source, nameof(DeleteAsync), ParameterShape.Keys, typeOfRecord, ToKeys(ids), token)!;

    public static Task<IRecord> UpsertAsync(IDataSource<TRecord, TKey> source, IRecord record, CancellationToken token)
        => AwaitResult<IRecord>(InvokeGeneric(source, nameof(UpsertAsync), ParameterShape.Record, record.GetType(), record, token));

    public static Task<int> UpsertAsync(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records, CancellationToken token)
        => SumGroupsAsync(source, nameof(UpsertAsync), records, token);

    public static Task<IRecord> UpdateAsync(IDataSource<TRecord, TKey> source, IRecord record, CancellationToken token)
        => AwaitResult<IRecord>(InvokeGeneric(source, nameof(UpdateAsync), ParameterShape.Record, record.GetType(), record, token));

    public static Task<int> UpdateAsync(IDataSource<TRecord, TKey> source, IEnumerable<IRecord> records, CancellationToken token)
        => SumGroupsAsync(source, nameof(UpdateAsync), records, token);
    #endregion

    #region Reflection helpers
    private static object? InvokeGeneric(IDataSource<TRecord, TKey> source, string methodName, ParameterShape shape, Type recordType, params object?[] args)
    {
        if (!recordType.IsClass || !recordType.IsAssignableTo(typeof(TRecord)))
            throw new ArgumentException($"'{recordType.Name}' must be a class implementing '{typeof(TRecord).Name}' to be used with '{source.GetType().Name}'.", nameof(recordType));
        var method = _genericMethods.GetOrAdd((methodName, shape, recordType), key =>
            typeof(IDataSource<TRecord, TKey>).GetMethods()
                .Single(m => m.Name == key.Name && m.IsGenericMethodDefinition && MatchesShape(m, key.Shape))
                .MakeGenericMethod(key.RecordType));
        // DoNotWrapExceptions so callers see the provider's exception, not a TargetInvocationException.
        return method.Invoke(source, BindingFlags.DoNotWrapExceptions, null, args, null);
    }

    private static bool MatchesShape(MethodInfo method, ParameterShape shape)
    {
        var parameters = method.GetParameters();
        if (parameters.Length == 0)
            return false;
        var first = parameters[0].ParameterType;
        var t = method.GetGenericArguments()[0];
        return shape switch
        {
            ParameterShape.Record => first == t,
            ParameterShape.Records => first.IsGenericType
                && first.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                && first.GenericTypeArguments[0] == t,
            ParameterShape.Key => first == typeof(TKey),
            ParameterShape.Keys => first == typeof(IEnumerable<TKey>),
            _ => false
        };
    }

    /// <summary>
    /// Splits a possibly mixed collection by runtime type, copying each group into a T[] so it
    /// satisfies the generic overload's IEnumerable&lt;T&gt; parameter.
    /// </summary>
    private static IEnumerable<(Type Type, Array Records)> GroupByType(IEnumerable<IRecord> records)
    {
        foreach (var group in records.GroupBy(r => r.GetType()))
        {
            var items = group.ToArray();
            var typed = Array.CreateInstance(group.Key, items.Length);
            Array.Copy(items, typed, items.Length);
            yield return (group.Key, typed);
        }
    }

    private static TKey ToKey(IKey id)
        => id as TKey ?? throw new ArgumentException($"Key of type '{id?.GetType().Name ?? "null"}' is not a '{typeof(TKey).Name}'.", nameof(id));

    private static TKey[] ToKeys(IEnumerable<IKey> ids) => ids.Select(ToKey).ToArray();

    private static async Task<TResult> AwaitResult<TResult>(object? task)
    {
        // Task<T> isn't covariant, so await it as Task and read Result off the concrete Task<T>.
        var awaitable = (Task)task!;
        await awaitable.ConfigureAwait(false);
        return (TResult)awaitable.GetType().GetProperty(nameof(Task<object>.Result))!.GetValue(awaitable)!;
    }

    private static async Task<int> SumGroupsAsync(IDataSource<TRecord, TKey> source, string methodName, IEnumerable<IRecord> records, CancellationToken token)
    {
        var total = 0;
        foreach (var group in GroupByType(records))
            total += await ((Task<int>)InvokeGeneric(source, methodName, ParameterShape.Records, group.Type, group.Records, token)!).ConfigureAwait(false);
        return total;
    }
    #endregion
}
