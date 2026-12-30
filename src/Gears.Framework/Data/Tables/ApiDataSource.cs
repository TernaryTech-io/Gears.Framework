using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tables;

/// <summary>What an <see cref="ApiDataSource{TData, TRecord}"/> reads and writes through. Its factory fills it in.</summary>
public sealed class ApiDataSourceOptions
{
    /// <summary>The client of the API the connection is for.</summary>
    public ITableClient Client { get; set; } = null!;

    /// <summary>What was read a moment ago, shared by the application's data sources.</summary>
    public TableReads Reads { get; set; } = null!;
}

/// <summary>
/// The base for data sources over an API's tables (<see cref="ITableClient"/>): a spreadsheet whose
/// sheets are its tables. Its records are <see cref="ExternalRecord"/>s: <see cref="DbTableAttribute"/>
/// names a record's table and <see cref="DbColumnAttribute"/> each property's column.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Queries run in memory, over the whole table: an API like this can't filter.</item>
/// <item>An update reads the row again and writes only the cells whose values changed, so a formula, or a
/// value its property can't hold, stays as it is.</item>
/// <item>A key property stored as <see cref="TableSchema.RowNumber"/> is the row's number, for a table with
/// no key column of its own. It names another row once a row above it is inserted or deleted.</item>
/// </list>
/// </remarks>
/// <typeparam name="TData">The concrete data source type deriving from this class.</typeparam>
/// <typeparam name="TRecord">The record interface served by this data source.</typeparam>
[DataSourceProvider(DataSourceProvider.Api)]
public abstract class ApiDataSource<TData, TRecord> : DataSource<TRecord, Key>
    where TRecord : IRecord
    where TData : class, IDataSource<TRecord, Key>
{
    private readonly ITableClient _client;
    private readonly TableReads _reads;

    /// <summary>The settings the data source was created with.</summary>
    public readonly DatabaseSettings Settings;

    /// <summary>Initializes a new instance of the <see cref="ApiDataSource{TData, TRecord}"/> class.</summary>
    /// <param name="options">The client to read and write through.</param>
    /// <param name="settings">The settings; <see cref="DataSourceSettings.ConnectionString"/> is what the client was opened with.</param>
    /// <param name="logger">The logger used by the data source.</param>
    protected ApiDataSource(ApiDataSourceOptions options, DatabaseSettings settings, ILogger logger) : base(logger)
    {
        _client = options.Client;
        _reads = options.Reads;
        Settings = settings;
        ProviderType = DataSourceProvider.Api;
    }

    /// <summary>Whether its tables can be listed.</summary>
    public override async Task<bool> TestConnectionAsync(CancellationToken token = default)
    {
        try
        {
            await _client.ListAsync(token);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Logger.LogWarning(e, "{DataSource} can't be reached.", GetType().Name);
            return false;
        }
    }

    /// <summary>Every record of the table, read into memory.</summary>
    /// <inheritdoc/>
    public override IQueryable<T> AsQueryable<T>()
        => Wait(async () =>
        {
            var map = TableMap.Of(typeof(T));
            var data = await _reads.ReadAsync(_client, Settings.ConnectionString, map.Table);
            return data.Rows.Select(row => (T)map.Read(row)).ToList();
        }).AsQueryable();

    /// <inheritdoc/>
    /// <exception cref="RecordNotFoundException">No row has the key.</exception>
    public override async Task<T> FetchAsync<T>(Key id, CancellationToken token = default)
    {
        var map = TableMap.Of(typeof(T));
        var data = await _reads.ReadAsync(_client, Settings.ConnectionString, map.Table, token);
        return map.Rows(data, id).FirstOrDefault() is { } row ? (T)map.Read(row) : throw new RecordNotFoundException(typeof(T), id);
    }

    /// <inheritdoc/>
    public override async Task<int> InsertAsync<T>(IEnumerable<T> records, CancellationToken token = default)
        => (await WriteAsync([.. records], (_, _) => null, token)).Count;

    /// <summary>Updates each record's row: the cells whose values changed.</summary>
    /// <exception cref="RecordNotFoundException">No row has a record's key.</exception>
    /// <inheritdoc/>
    public override async Task<int> UpdateAsync<T>(IEnumerable<T> records, CancellationToken token = default)
        => (await WriteAsync([.. records], (map, record) => map.KeyOf(record) ?? throw new InvalidOperationException($"{typeof(T).Name} has no key, so it can't be updated."),
            token, insertMissing: false)).Count;

    /// <summary>Updates the records whose keys have a row, and adds the others.</summary>
    /// <inheritdoc/>
    public override async Task<int> UpsertAsync<T>(IEnumerable<T> records, CancellationToken token = default)
        => (await WriteAsync([.. records], (map, record) => map.KeyOf(record), token)).Count;

    /// <inheritdoc/>
    public override async Task DeleteAsync<T>(IEnumerable<Key> ids, CancellationToken token = default)
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        List<Key> keys = [.. ids];
        if (keys.Count == 0)
            return;
        var map = TableMap.Of(typeof(T));
        await _reads.WriteAsync(Settings.ConnectionString, map.Table, async () =>
        {
            var data = await _client.ReadAsync(map.Table, token);
            List<long> rows = [.. keys.Select(k => map.One(data, k)?.Number).OfType<long>().Distinct()];
            if (rows.Count > 0)
                await _client.DeleteAsync(map.Table, rows, token);
            return rows.Count;
        }, token);
    }

    /// <summary>
    /// Writes the records in one go, reading the table first: those <paramref name="keyOf"/> gives a
    /// key are matched to their rows, the rest are added.
    /// </summary>
    private async Task<IReadOnlyList<T>> WriteAsync<T>(IReadOnlyList<T> records, Func<TableMap, T, Key?> keyOf, CancellationToken token, bool insertMissing = true)
        where T : class, TRecord
    {
        ReadOnlyDataSourceException.ThrowIfReadOnly(this);
        if (records.Count == 0)
            return records;
        var map = TableMap.Of(typeof(T));
        return await _reads.WriteAsync(Settings.ConnectionString, map.Table, async () =>
        {
            var data = await _client.ReadAsync(map.Table, token);
            List<TableRow> changes = [];
            List<T> added = [];
            foreach (var record in records)
            {
                var row = keyOf(map, record) is { } key ? map.One(data, key) : null;
                if (row is not null)
                {
                    if (map.Changes(record, row) is { Count: > 0 } cells)
                        changes.Add(new TableRow(row.Number, cells));
                }
                // A row number can't be chosen: a record with one that's gone was deleted.
                else if (insertMissing && (!map.KeyedByRow || map.KeyOf(record) is null || keyOf(map, record) is null))
                    added.Add(record);
                else
                    throw new RecordNotFoundException(typeof(T), record.Id);
            }
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in map.HasKeyColumns ? added : [])
            {
                var key = map.KeyOf(record) ?? throw new InvalidOperationException(
                    $"A new {typeof(T).Name} needs its {map.KeyNames}: {map.Table} doesn't number its own rows.");
                if (!taken.Add(key.ToString()) || map.Rows(data, key).Any())
                    throw new InvalidOperationException($"{map.Table} already has a row whose {map.KeyNames} is {key}.");
            }
            if (changes.Count > 0)
                await _client.UpdateAsync(map.Table, changes, token);
            if (added.Count > 0)
            {
                var numbers = await _client.AppendAsync(map.Table, [.. added.Select(map.Cells)], token);
                for (var i = 0; i < added.Count && i < numbers.Count; i++)
                    map.SetRow(added[i], numbers[i]);
            }
            return records;
        }, token);
    }

    /// <summary>
    /// Runs an async call from a synchronous one, off the caller's synchronization context.
    /// </summary>
    private static T Wait<T>(Func<Task<T>> call) => Task.Run(call).GetAwaiter().GetResult();

    #region The other overloads
    /// <inheritdoc/>
    public override bool TestConnection() => Wait(() => TestConnectionAsync());
    /// <inheritdoc/>
    public override T Fetch<T>(Key id) => Wait(() => FetchAsync<T>(id));
    /// <inheritdoc/>
    public override T Insert<T>(T record) => Wait(() => InsertAsync(record));
    /// <inheritdoc/>
    public override int Insert<T>(IEnumerable<T> records) => Wait(() => InsertAsync(records));
    /// <inheritdoc/>
    public override T Update<T>(T record) => Wait(() => UpdateAsync(record));
    /// <inheritdoc/>
    public override int Update<T>(IEnumerable<T> records) => Wait(() => UpdateAsync(records));
    /// <inheritdoc/>
    public override T Upsert<T>(T record) => Wait(() => UpsertAsync(record));
    /// <inheritdoc/>
    public override int Upsert<T>(IEnumerable<T> records) => Wait(() => UpsertAsync(records));
    /// <inheritdoc/>
    public override void Delete<T>(Key id) => Delete<T>([id]);
    /// <inheritdoc/>
    public override void Delete<T>(T record) => Delete<T>([record.Id]);
    /// <inheritdoc/>
    public override void Delete<T>(IEnumerable<T> records) => Delete<T>(records.Select(r => r.Id).ToList());
    /// <inheritdoc/>
    public override void Delete<T>(IEnumerable<Key> ids) => Wait(async () => { await DeleteAsync<T>(ids); return true; });
    /// <inheritdoc/>
    public override async Task<T> InsertAsync<T>(T record, CancellationToken token = default)
    {
        await InsertAsync<T>((IEnumerable<T>)[record], token);
        return record;
    }
    /// <inheritdoc/>
    public override async Task<T> UpdateAsync<T>(T record, CancellationToken token = default)
    {
        await UpdateAsync<T>((IEnumerable<T>)[record], token);
        return record;
    }
    /// <inheritdoc/>
    public override async Task<T> UpsertAsync<T>(T record, CancellationToken token = default)
    {
        await UpsertAsync<T>((IEnumerable<T>)[record], token);
        return record;
    }
    /// <inheritdoc/>
    public override Task DeleteAsync<T>(Key id, CancellationToken token = default) => DeleteAsync<T>((IEnumerable<Key>)[id], token);
    /// <inheritdoc/>
    public override Task DeleteAsync<T>(T record, CancellationToken token = default) => DeleteAsync<T>((IEnumerable<Key>)[record.Id], token);
    /// <inheritdoc/>
    public override Task DeleteAsync<T>(IEnumerable<T> records, CancellationToken token = default) => DeleteAsync<T>(records.Select(r => r.Id).ToList(), token);
    /// <summary>Nothing is held open between calls.</summary>
    public override void Dispose() => GC.SuppressFinalize(this);
    #endregion
}

/// <summary>How a record type's properties map to its table's columns.</summary>
internal sealed class TableMap
{
    private static readonly ConcurrentDictionary<Type, TableMap> Maps = new();

    private readonly Type _type;
    private readonly List<(PropertyInfo Property, string Column)> _columns;
    private readonly List<(PropertyInfo Property, string Column)> _keys;

    private TableMap(Type type)
    {
        if (!ExternalKeys.IsExternal(type))
            throw new NotSupportedException($"{type.Name} isn't an {nameof(ExternalRecord)}: an API's tables hold only records of tables it already has.");
        _type = type;
        Table = type.GetCustomAttribute<DbTableAttribute>()?.Name ?? type.Name;
        _columns = [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.DeclaringType != typeof(ExternalRecord) && p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                && !p.IsDefined(typeof(System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute), true) && IsValue(p.PropertyType))
            .Select(p => (p, p.GetCustomAttribute<DbColumnAttribute>()?.Name ?? p.Name))];
        _keys = [.. ExternalKeys.Properties(type).Select(k => (k, _columns.First(c => c.Property.Name == k.Name).Column))];
    }

    public static TableMap Of(Type type) => Maps.GetOrAdd(type, static t => new TableMap(t));

    public string Table { get; }

    /// <summary>Whether its key is the row's number.</summary>
    public bool KeyedByRow => _keys.Any(k => k.Column == TableSchema.RowNumber);

    /// <summary>Whether its key is the table's own columns.</summary>
    public bool HasKeyColumns => _keys.Count > 0 && !KeyedByRow;

    public string KeyNames => string.Join(" and ", _keys.Select(k => k.Property.Name));

    public Key? KeyOf(IRecord record) => _keys.Count == 0 || record.Id is not { IsNull: false } key ? null : key;

    public object Read(TableRow row)
    {
        var record = Activator.CreateInstance(_type)!;
        foreach (var (property, column) in _columns)
            if (Value(property, column, row) is { } value)
                property.SetValue(record, value);
        return record;
    }

    /// <summary>The rows with a key: one, unless the table has the same key twice.</summary>
    public IEnumerable<TableRow> Rows(TableData data, Key key)
    {
        var values = ExternalKeys.Values(_type, key);
        return data.Rows.Where(row => _keys.Select((k, i) => Equals(Value(k.Property, k.Column, row), values[i])).All(same => same));
    }

    /// <summary>The row to change for a key; null when there's none.</summary>
    /// <exception cref="InvalidOperationException">Several rows have it, so which to change isn't known.</exception>
    public TableRow? One(TableData data, Key key)
    {
        List<TableRow> rows = [.. Rows(data, key).Take(2)];
        return rows.Count < 2 ? rows.FirstOrDefault()
            : throw new InvalidOperationException($"{Table} has more than one row whose {KeyNames} is {key} (rows {rows[0].Number} and {rows[1].Number}), so it can't tell which to change.");
    }

    /// <summary>The cells whose values the record changes.</summary>
    public Dictionary<string, object?> Changes(object record, TableRow row)
    {
        Dictionary<string, object?> cells = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (property, column) in _columns.Where(c => !_keys.Any(k => k.Column == c.Column)))
        {
            var now = property.GetValue(record);
            var stored = Value(property, column, row);
            // A cell a property that must have a value can't read gives its default, as Read leaves it.
            if (stored is null && property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null)
                stored = Activator.CreateInstance(property.PropertyType);
            if (!Equals(now, stored) && !(now is null or "" && stored is null or ""))
                cells[column] = TableValues.From(now);
        }
        return cells;
    }

    /// <summary>A new row's cells: every value the record has.</summary>
    public IReadOnlyDictionary<string, object?> Cells(object record)
        => _columns.Where(c => c.Column != TableSchema.RowNumber)
            .Select(c => (c.Column, Value: TableValues.From(c.Property.GetValue(record)))).Where(c => c.Value is not null)
            .ToDictionary(c => c.Column, c => c.Value, StringComparer.OrdinalIgnoreCase);

    public void SetRow(object record, long number)
    {
        foreach (var (property, _) in _keys.Where(k => k.Column == TableSchema.RowNumber))
            property.SetValue(record, TableValues.To(number, property.PropertyType));
    }

    private static object? Value(PropertyInfo property, string column, TableRow row)
        => TableValues.To(column == TableSchema.RowNumber ? row.Number : row[column], property.PropertyType);

    private static bool IsValue(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Guid)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(TimeSpan);
    }
}
