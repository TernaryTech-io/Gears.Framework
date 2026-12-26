using System.Security.Cryptography;

namespace Gears.Data;

/// <summary>Stream wrappers the storage providers share: a range of a stream, a hash check, a stream that owns what it reads from, and a hashing pass-through.</summary>
public static class StorageStreams
{
    /// <summary>
    /// The part of a seekable stream from <paramref name="offset"/>, <paramref name="length"/>
    /// bytes long (or to the end). It's seekable within the range, and disposing it disposes
    /// <paramref name="inner"/>.
    /// </summary>
    /// <param name="inner">A seekable stream.</param>
    /// <param name="offset">Where the range starts; at most the stream's length.</param>
    /// <param name="length">How many bytes; null for the rest. Cut at the end.</param>
    /// <exception cref="ArgumentException"><paramref name="inner"/> isn't seekable.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The offset is negative or past the end.</exception>
    public static Stream Range(Stream inner, long offset, long? length = null)
    {
        if (!inner.CanSeek)
            throw new ArgumentException("A range needs a seekable stream.", nameof(inner));
        var (start, count) = Clamp(inner.Length, offset, length);
        return new RangeStream(inner, start, count);
    }

    /// <summary>
    /// A stream that checks <paramref name="inner"/>'s SHA-256 as it's read: when the last byte
    /// has been read, a mismatch throws <see cref="FileStorageException"/> instead of returning
    /// it, and so does content that ends early or runs long. It reads forward only.
    /// </summary>
    /// <param name="inner">The content, read from its start.</param>
    /// <param name="sha256">The expected hash, as hex.</param>
    /// <param name="length">The content's length.</param>
    /// <param name="name">The file's name, for the error.</param>
    public static Stream VerifySha256(Stream inner, string sha256, long length, string name)
        => new VerifyingStream(inner, sha256, length, name);

    /// <summary>A stream that disposes <paramref name="owner"/> (such as the file store it reads through) after <paramref name="inner"/>.</summary>
    /// <param name="inner">The stream.</param>
    /// <param name="owner">What to dispose with it.</param>
    public static Stream OwnedBy(Stream inner, IDisposable owner) => new OwnedStream(inner, owner);

    /// <summary>
    /// The offset and length of a range of content <paramref name="total"/> bytes long, with the
    /// length cut at the end.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The offset is negative or past the end, or the length is negative.</exception>
    public static (long Offset, long Length) Clamp(long total, long offset, long? length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, total);
        if (length is { } value)
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(length));
        var rest = total - offset;
        return (offset, length is { } wanted ? Math.Min(wanted, rest) : rest);
    }

    /// <summary>The base of the read-only wrappers.</summary>
    private abstract class ReadOnlyStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private sealed class RangeStream(Stream inner, long start, long length) : ReadOnlyStream
    {
        private long _position;

        public override bool CanSeek => true;
        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(Span<byte> buffer)
        {
            var count = Take(buffer.Length);
            if (count == 0)
                return 0;
            inner.Position = start + _position;
            var read = inner.Read(buffer[..count]);
            _position += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = Take(buffer.Length);
            if (count == 0)
                return 0;
            inner.Position = start + _position;
            var read = await inner.ReadAsync(buffer[..count], cancellationToken);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset
            };
            ArgumentOutOfRangeException.ThrowIfNegative(target, nameof(offset));
            _position = target;
            return _position;
        }

        private int Take(int wanted) => (int)Math.Max(0, Math.Min(wanted, length - _position));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }

    private sealed class VerifyingStream(Stream inner, string sha256, long length, string name) : ReadOnlyStream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _read;
        private bool _checked;

        public override bool CanSeek => false;
        public override long Length => length;

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException("A checked stream reads forward only.");
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A checked stream reads forward only.");

        public override int Read(Span<byte> buffer) => Took(buffer, inner.Read(buffer));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            return Took(buffer.Span, read);
        }

        private int Took(Span<byte> buffer, int read)
        {
            if (read > 0)
            {
                _hash.AppendData(buffer[..read]);
                _read += read;
                if (_read > length)
                    throw new FileStorageException($"The content of '{name}' is longer than the {length} bytes stored.");
            }
            else if (_read < length && buffer.Length > 0)
                throw new FileStorageException($"The content of '{name}' is incomplete: read {_read} of {length} bytes.");
            if (_read == length && !_checked)
            {
                _checked = true;
                var actual = Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
                    throw new FileStorageException($"The content of '{name}' failed hash verification.");
            }
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
                inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            _hash.Dispose();
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }

    private sealed class OwnedStream(Stream inner, IDisposable owner) : ReadOnlyStream
    {
        private bool _disposed;

        public override bool CanSeek => inner.CanSeek;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                try
                {
                    inner.Dispose();
                }
                finally
                {
                    owner.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                try
                {
                    await inner.DisposeAsync();
                }
                finally
                {
                    if (owner is IAsyncDisposable async)
                        await async.DisposeAsync();
                    else
                        owner.Dispose();
                }
            }
            await base.DisposeAsync();
        }
    }
}

/// <summary>
/// A read-through stream that hashes what's read from it with SHA-256, for stores that don't
/// hash content themselves. It doesn't dispose the stream it reads.
/// </summary>
/// <param name="inner">The stream to read.</param>
public sealed class Sha256ReadStream(Stream inner) : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private string? _sha256;

    /// <summary>How many bytes have been read.</summary>
    public long BytesRead { get; private set; }

    /// <summary>The hash of everything read, as lowercase hex. Taking it ends the hashing: read nothing after.</summary>
    public string Sha256 => _sha256 ??= Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();

    /// <inheritdoc/>
    public override bool CanRead => true;
    /// <inheritdoc/>
    public override bool CanSeek => false;
    /// <inheritdoc/>
    public override bool CanWrite => false;
    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => BytesRead;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        var read = inner.Read(buffer);
        Took(buffer[..read]);
        return read;
    }

    /// <inheritdoc/>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken);
        Took(buffer.Span[..read]);
        return read;
    }

    private void Took(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
            return;
        if (_sha256 != null)
            throw new InvalidOperationException("The hash was already taken.");
        _hash.AppendData(data);
        BytesRead += data.Length;
    }

    /// <inheritdoc/>
    public override void Flush() { }
    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _hash.Dispose();
        base.Dispose(disposing);
    }
}
