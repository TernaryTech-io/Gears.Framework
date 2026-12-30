using System.Collections.Concurrent;

namespace Gears.Data.Tables;

/// <summary>
/// Tables read a moment ago, kept for a few seconds: an API allows only so many calls a minute, and
/// one page reads the same sheet several times. Readers asking at once share one call. A write
/// through the same <see cref="TableReads"/> is seen at once; one made elsewhere (in the
/// spreadsheet itself, or by another process) within <see cref="DefaultKeep"/>.
/// </summary>
/// <param name="keep">How long a read is kept: <see cref="DefaultKeep"/> by default.</param>
/// <param name="time">The clock.</param>
public sealed class TableReads(TimeSpan? keep = null, TimeProvider? time = null)
{
    /// <summary>How long a read is kept unless told otherwise.</summary>
    public static readonly TimeSpan DefaultKeep = TimeSpan.FromSeconds(10);

    private sealed record Entry(Lazy<Task<TableData>> Data, DateTimeOffset Until);

    private readonly TimeSpan _keep = keep ?? DefaultKeep;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(string, string), Entry> _entries = new();
    private readonly ConcurrentDictionary<(string, string), SemaphoreSlim> _writes = new();

    /// <summary>A table's data: what was read a moment ago, or read now.</summary>
    /// <param name="client">Reads it.</param>
    /// <param name="connection">What the client was opened with: one table name in two spreadsheets is two tables.</param>
    /// <param name="table">The table's name.</param>
    /// <param name="token">A token to stop waiting. The read goes on for the others waiting on it.</param>
    public async Task<TableData> ReadAsync(ITableClient client, string connection, string table, CancellationToken token = default)
    {
        var now = _time.GetUtcNow();
        foreach (var (old, _) in _entries.Where(e => e.Value.Until <= now))
            _entries.TryRemove(old, out _);
        var key = (connection, table);
        var entry = _entries.GetOrAdd(key, _ => new Entry(new Lazy<Task<TableData>>(async () => await client.ReadAsync(table, CancellationToken.None)), now + _keep));
        try
        {
            return await entry.Data.Value.WaitAsync(token);
        }
        catch when (entry.Data.Value.IsFaulted || entry.Data.Value.IsCanceled)
        {
            // A failure isn't kept: the next reader tries again.
            _entries.TryRemove(new KeyValuePair<(string, string), Entry>(key, entry));
            throw;
        }
    }

    /// <summary>
    /// Runs a write to a table, one at a time: rows are addressed by number, so a delete between
    /// another write's read and its change would move them. What was read before it is forgotten.
    /// </summary>
    public async Task<T> WriteAsync<T>(string connection, string table, Func<Task<T>> write, CancellationToken token = default)
    {
        var gate = _writes.GetOrAdd((connection, table), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token);
        try
        {
            return await write();
        }
        finally
        {
            Forget(connection, table);
            gate.Release();
        }
    }

    /// <summary>Forgets what was read of a table, so the next reader reads it again.</summary>
    public void Forget(string connection, string table) => _entries.TryRemove((connection, table), out _);

    /// <summary>Forgets everything read: what was written elsewhere is seen by the next reader.</summary>
    public void Forget() => _entries.Clear();
}
