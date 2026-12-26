using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// Reads stored content's <see cref="DataChunk"/>s as a stream, a window of chunks at a time, so
/// memory stays flat for large files. It's seekable within its range, and checks each chunk's
/// place and length as it loads it (the hash is checked by a wrapper; see
/// <see cref="StorageStreams.VerifySha256"/>). It reads through the context it's given, which
/// must stay open while it's read.
/// </summary>
internal sealed class ChunkReadStream : Stream
{
    private readonly DbContext _db;
    private readonly StoredContent _content;
    private readonly int _chunkSize;
    private readonly long _start;
    private readonly long _length;
    private readonly int _window;
    private readonly ILogger _logger;
    private readonly string _name;
    private readonly Queue<DataChunk> _loaded = new();
    private DataChunk? _current;
    private long _position;

    /// <param name="db">The context the chunks are read through.</param>
    /// <param name="content">The content.</param>
    /// <param name="start">Where the range starts.</param>
    /// <param name="length">How long the range is (already cut at the end).</param>
    /// <param name="window">How many chunks to read per query.</param>
    /// <param name="logger">Where chunk reads are logged.</param>
    public ChunkReadStream(DbContext db, StoredContent content, long start, long length, int window, ILogger logger)
    {
        _db = db;
        _content = content;
        _start = start;
        _length = length;
        _window = Math.Max(1, window);
        _logger = logger;
        _name = content.Id.ToString();
        _chunkSize = content.ChunkSize ?? 0;
        var expected = _chunkSize > 0 ? (content.Length + _chunkSize - 1) / _chunkSize : 0;
        if (content.Length > 0 && _chunkSize <= 0)
            throw new FileStorageException($"The content {_name} is corrupt: it has no chunk size.");
        if (content.ChunkCount is { } count && count != expected)
            throw new FileStorageException($"The content {_name} is incomplete: it lists {count} chunks, but {content.Length} bytes need {expected}.");
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0 || _position >= _length)
            return 0;
        var order = OrderAt(_position);
        if (!HasChunk(order))
            Accept(order, Window(order).ToList());
        return CopyOut(buffer);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0 || _position >= _length)
            return 0;
        var order = OrderAt(_position);
        if (!HasChunk(order))
            Accept(order, await Window(order).ToListAsync(cancellationToken));
        return CopyOut(buffer.Span);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => _length + offset
        };
        ArgumentOutOfRangeException.ThrowIfNegative(target, nameof(offset));
        _position = target;
        return _position;
    }

    /// <summary>The chunk holding a position in the range.</summary>
    private long OrderAt(long position) => (_start + position) / _chunkSize;

    /// <summary>Whether the chunk is the current one, or next in the loaded window (dropping those before it).</summary>
    private bool HasChunk(long order)
    {
        if (_current?.Order == order)
            return true;
        while (_loaded.TryPeek(out var next) && next.Order < order)
            _loaded.Dequeue();
        if (_loaded.TryPeek(out var head) && head.Order == order)
        {
            _current = _loaded.Dequeue();
            return true;
        }
        _loaded.Clear();
        return false;
    }

    /// <summary>The query for the window of chunks from <paramref name="order"/> to the end of the range.</summary>
    private IQueryable<DataChunk> Window(long order)
    {
        var last = OrderAt(_length - 1);
        var to = (int)Math.Min(order + _window - 1, last);
        var from = (int)order;
        var id = _content.Id;
        return _db.Set<DataChunk>()
            .AsNoTracking()
            .Where(c => c.StorageId == id && c.Order >= from && c.Order <= to)
            .OrderBy(c => c.Order);
    }

    /// <summary>Checks a loaded window (each chunk in its place, at its length) and makes its first chunk current.</summary>
    private void Accept(long order, List<DataChunk> chunks)
    {
        var last = OrderAt(_length - 1);
        var expected = Math.Min(order + _window - 1, last) - order + 1;
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            if (chunk.Order != order + i)
                throw new FileStorageException($"The content {_name} is corrupt: expected chunk {order + i} but found chunk {chunk.Order}.");
            var size = (int)Math.Min(_chunkSize, _content.Length - (long)chunk.Order * _chunkSize);
            if (chunk.Data.Length != size)
                throw new FileStorageException($"The content {_name} is corrupt: chunk {chunk.Order} holds {chunk.Data.Length} bytes, not {size}.");
        }
        if (chunks.Count < expected)
            throw new FileStorageException($"The content {_name} is incomplete: chunk {order + chunks.Count} is missing.");
        if (_logger.IsEnabled(LogLevel.Trace))
            _logger.LogTrace("Read chunks {First}-{Last} of {ContentId}.", order, order + chunks.Count - 1, _name);
        foreach (var chunk in chunks)
            _loaded.Enqueue(chunk);
        _current = _loaded.Dequeue();
    }

    private int CopyOut(Span<byte> buffer)
    {
        var chunk = _current!;
        var inChunk = (int)(_start + _position - (long)chunk.Order * _chunkSize);
        var count = (int)Math.Min(Math.Min(buffer.Length, chunk.Data.Length - inChunk), _length - _position);
        chunk.Data.AsSpan(inChunk, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
