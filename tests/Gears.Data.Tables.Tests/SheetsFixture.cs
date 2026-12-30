using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tables.Tests;

/// <summary>Sheets in memory, with their header in row 1, that count the calls made.</summary>
public sealed class MemorySheets : ITableClient, ITableClientFactory
{
    public Dictionary<string, List<object?[]>> Sheets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int Reads { get; private set; }
    /// <summary>Every cell written by an update: <c>Sheet!row.column</c>.</summary>
    public List<string> Written { get; } = [];
    public string? Opened { get; private set; }

    public ITableClient Open(string connectionString)
    {
        Opened = connectionString;
        return this;
    }

    public Task<IReadOnlyList<TableInfo>> ListAsync(CancellationToken token = default)
        => Task.FromResult<IReadOnlyList<TableInfo>>([.. Sheets.Select(s => new TableInfo(s.Key, s.Value[0].Length))]);

    public Task<TableData> ReadAsync(string table, CancellationToken token = default)
    {
        Reads++;
        var rows = Sheets[table];
        var header = TableSchema.Header(rows[0]);
        return Task.FromResult(new TableData([.. header.Select(h => h.Name)], [.. rows.Skip(1)
            .Select((r, i) => new TableRow(i + 2, header.ToDictionary(h => h.Name, h => r[h.Index], StringComparer.OrdinalIgnoreCase)))
            .Where(r => r.Values.Values.Any(v => !TableSchema.IsEmpty(v)))]));
    }

    public Task<IReadOnlyList<long>> AppendAsync(string table, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, CancellationToken token = default)
    {
        List<long> numbers = [];
        foreach (var row in rows)
        {
            Sheets[table].Add([.. Sheets[table][0].Select(h => row.GetValueOrDefault((string)h!))]);
            numbers.Add(Sheets[table].Count);
        }
        return Task.FromResult<IReadOnlyList<long>>(numbers);
    }

    public Task UpdateAsync(string table, IReadOnlyList<TableRow> rows, CancellationToken token = default)
    {
        foreach (var row in rows)
            foreach (var (column, value) in row.Values)
            {
                Sheets[table][(int)row.Number - 1][Array.IndexOf(Sheets[table][0], column)] = value;
                Written.Add($"{table}!{row.Number}.{column}");
            }
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string table, IReadOnlyList<long> rows, CancellationToken token = default)
    {
        foreach (var row in rows.OrderDescending())
            Sheets[table].RemoveAt((int)row - 1);
        return Task.CompletedTask;
    }
}

public interface ISales : IRecord;

/// <summary>A sheet with a key column of its own.</summary>
[DbTable("Orders")]
public class Order : ExternalRecord, ISales
{
    [DbColumn("Order ID"), Key(Generated = KeyGeneration.None)] public string OrderId { get; set; } = "";
    public string? Customer { get; set; }
    public decimal? Total { get; set; }
    public DateOnly? Placed { get; set; }
    public bool Paid { get; set; }
}

/// <summary>A sheet without one: its rows are known by their numbers.</summary>
[DbTable("Notes")]
public class Note : ExternalRecord, ISales
{
    [DbColumn(TableSchema.RowNumber), Key(Generated = KeyGeneration.Database)] public int RowNumber { get; set; }
    public string? Text { get; set; }
}

public class SalesDb(ApiDataSourceOptions options, DatabaseSettings settings, ILogger logger) : ApiDataSource<SalesDb, ISales>(options, settings, logger);

public class SalesProvider(ILogger<SalesProvider> logger, ApiDataSourceFactory factory) : ApiDataProvider<SalesDb, ISales>(logger, factory);

public interface IArchive : IRecord;

[DbTable("Notes")]
public class ArchivedNote : ExternalRecord, IArchive
{
    [DbColumn(TableSchema.RowNumber), Key(Generated = KeyGeneration.Database)] public int RowNumber { get; set; }
    public string? Text { get; set; }
}

[ReadOnlyAccess]
public class ArchiveDb(ApiDataSourceOptions options, DatabaseSettings settings, ILogger logger) : ApiDataSource<ArchiveDb, IArchive>(options, settings, logger);

public class ArchiveProvider(ILogger<ArchiveProvider> logger, ApiDataSourceFactory factory) : ApiDataProvider<ArchiveDb, IArchive>(logger, factory);
