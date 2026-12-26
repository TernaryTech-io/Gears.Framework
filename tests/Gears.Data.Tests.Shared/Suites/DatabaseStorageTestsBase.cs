using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// The Project Database's file content as a storage provider (<see cref="DatabaseStorageProvider"/>
/// over the provider's file store): the storage contract, plus what's particular to it. That's
/// content written the old way being readable, whole reads checked and range reads not, chunks
/// read in windows, writes not touching the catalog, and memory staying flat for large files.
/// </summary>
public abstract class DatabaseStorageTestsBase : StorageProviderTestsBase
{
    private readonly List<ProviderTestHost> _hosts = [];
    private ProviderTestHost? _host;
    private DatabaseStorageProvider? _storage;

    /// <summary>Creates a provider host; the derived (provider) test class supplies it.</summary>
    protected abstract ProviderTestHost CreateHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel);

    /// <summary>A host with default settings whose database has been created.</summary>
    protected ProviderTestHost Host => _host ??= NewHost();

    /// <inheritdoc/>
    protected override IStorageProvider Storage => _storage ??= StorageOf(Host);

    /// <inheritdoc/>
    protected override string UnknownId => Key.NewKey().ToString();

    /// <summary>Whether the provider stores files as <see cref="DataChunk"/> rows.</summary>
    protected bool IsChunkedStore => Host.StoresFileChunks;

    /// <summary>Another host, with its database created.</summary>
    protected ProviderTestHost NewHost(Action<DatabaseSettings>? configure = null)
    {
        var host = CreateHost(configure, LogLevel.Trace);
        _hosts.Add(host);
        host.CreateDatabase();
        Assert.SkipUnless(host.HasFileStore, $"{host.ProviderName} has no file store.");
        return host;
    }

    /// <summary>The Database storage over a host's file store.</summary>
    protected static DatabaseStorageProvider StorageOf(ProviderTestHost host) => new(host.OpenFileStore);

    [Fact]
    public async Task Entries_CarryTheHash_AndTheKind()
    {
        var content = Content(Boundary + 10, 7);
        var entry = await Write(content);

        Assert.Equal(DatabaseStorageProvider.StorageKind, Storage.Kind);
        Assert.Equal("/" + entry.Id, entry.Path);
        Assert.NotNull(entry.Hash);
        Assert.Equal(StorageHash.Sha256, entry.Hash!.Algorithm);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant(), entry.Hash.Value);
        if (IsChunkedStore)
        {
            Assert.Equal(Host.Settings.FileStorage.ChunkSize.ToString(), entry.Properties[DatabaseStorageProvider.ChunkSizeProperty]);
            Assert.Equal("2", entry.Properties[DatabaseStorageProvider.ChunkCountProperty]);
        }
    }

    [Fact]
    public async Task FileUploadedTheOldWay_ReadsThroughTheStorage()
    {
        var content = Content(700_000, 8);
        var record = Host.Provider.Upload(FileRecord.FromStream(new MemoryStream(content), "old.bin"));

        var entry = await Storage.GetAsync(record.StorageId.ToString(), Token);

        Assert.NotNull(entry);
        Assert.Equal(content.Length, entry!.Size);
        Assert.Equal(content, await Read(entry));
        Assert.Equal(content.AsSpan(1000, 5000).ToArray(), await Read(entry, new ByteRange(1000, 5000)));
    }

    [Fact]
    public async Task Write_LeavesTheCatalogAlone()
    {
        await Write(Content(500));

        using var store = Host.OpenFileStore();
        Assert.Empty(store.ListFiles(includeDeleted: true));
    }

    [Fact]
    public async Task WholeRead_DetectsTamperedContent_ButARangeDoesNot()
    {
        Assert.SkipUnless(IsChunkedStore, "Only chunked stores' chunks can be changed here.");
        var entry = await Write(Content(10_000, 9));
        using (var db = (IDataSource<IFileStorage, Key>)Host.OpenFileStore())
        {
            var chunk = db.Query<DataChunk>(q => q.First(c => c.StorageId == new Key(entry.Id)))!;
            chunk.Data[0] ^= 0xFF;
            db.Update(chunk);
        }

        await Assert.ThrowsAsync<FileStorageException>(() => Read(entry));
        Assert.Equal(100, (await Read(entry, new ByteRange(1, 100))).Length);
    }

    [Fact]
    public async Task Read_DetectsAMissingChunk()
    {
        var host = NewHost(s => s.FileStorage.ChunkSize = FileStorageSettings.MinChunkSize);
        Assert.SkipUnless(host.StoresFileChunks, "Only chunked stores' chunks can be removed here.");
        var storage = StorageOf(host);
        var entry = await storage.WriteAsync(null, "holed.bin", new MemoryStream(Content(10_000)), null, Token);
        using (var db = (IDataSource<IFileStorage, Key>)host.OpenFileStore())
            db.Delete(db.Query<DataChunk>(q => q.First(c => c.StorageId == new Key(entry.Id) && c.Order == 3))!);

        var ex = await Assert.ThrowsAsync<FileStorageException>(async () =>
        {
            await using var stream = await storage.OpenReadAsync(entry, new ByteRange(0, 9_000), Token);
            await stream.CopyToAsync(Stream.Null, Token);
        });
        Assert.Contains("chunk 3", ex.Message);
    }

    [Fact]
    public async Task Read_LoadsChunksInWindows()
    {
        var host = NewHost(s =>
        {
            s.FileStorage.ChunkSize = FileStorageSettings.MinChunkSize;
            s.FileStorage.ChunksPerSave = 4;
        });
        Assert.SkipUnless(host.StoresFileChunks, "Only chunked stores read in windows.");
        var storage = StorageOf(host);
        var content = Content(100 * 1024 + 17, 10);
        var entry = await storage.WriteAsync(null, "windows.bin", new MemoryStream(content), null, Token);
        host.Log.Clear();

        await using (var stream = await storage.OpenReadAsync(entry, null, Token))
        {
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, Token);
            Assert.Equal(content, copy.ToArray());
        }

        // 101 chunks, 4 a query.
        Assert.Equal(26, host.Log.At(LogLevel.Trace).Count(e => e.Message.StartsWith("Read chunks", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RandomRanges_OverSmallChunks_MatchTheContent()
    {
        var host = NewHost(s =>
        {
            s.FileStorage.ChunkSize = FileStorageSettings.MinChunkSize;
            s.FileStorage.ChunksPerSave = 3;
        });
        var storage = StorageOf(host);
        var content = Content(37_000, 11);
        var entry = await storage.WriteAsync(null, "ranges.bin", new MemoryStream(content), null, Token);
        var random = new Random(12);

        for (var i = 0; i < 40; i++)
        {
            var offset = random.Next(0, content.Length);
            var length = random.Next(0, 6_000);
            await using var stream = await storage.OpenReadAsync(entry, new ByteRange(offset, length), Token);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, Token);
            Assert.Equal(content.AsSpan(offset, Math.Min(length, content.Length - offset)).ToArray(), copy.ToArray());
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task LargeFile_WritesAndReads_WithFlatMemory()
    {
        const long size = 256L * 1024 * 1024;
        const long allowance = 96L * 1024 * 1024;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var baseline = GC.GetTotalMemory(true);
        var source = new GeneratedStream(size);

        var entry = await Storage.WriteAsync(null, "large.bin", source, null, Token);

        Assert.Equal(size, entry.Size);
        Assert.True(source.PeakMemory - baseline < allowance, $"Writing used {(source.PeakMemory - baseline) / 1048576} MB above the baseline.");

        long peak = 0, read = 0;
        var buffer = new byte[1024 * 1024];
        var check = new GeneratedStream(size);
        var expected = new byte[buffer.Length];
        await using (var stream = await Storage.OpenReadAsync(entry, null, Token))
        {
            int count;
            while ((count = await stream.ReadAsync(buffer, Token)) > 0)
            {
                await check.ReadExactlyAsync(expected.AsMemory(0, count), Token);
                Assert.True(buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(0, count)), $"The content differs near byte {read}.");
                read += count;
                peak = Math.Max(peak, GC.GetTotalMemory(false));
            }
        }
        Assert.Equal(size, read);
        Assert.True(peak - baseline < allowance, $"Reading used {(peak - baseline) / 1048576} MB above the baseline.");
    }

    /// <summary>A forward-only stream of generated bytes that notes the managed heap's peak as it's read.</summary>
    private sealed class GeneratedStream(long length) : Stream
    {
        private long _position;
        private uint _state = 2463534242;

        public long PeakMemory { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, length - _position);
            for (var i = 0; i < count; i++)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                buffer[i] = (byte)_state;
            }
            _position += count;
            PeakMemory = Math.Max(PeakMemory, GC.GetTotalMemory(false));
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        foreach (var host in _hosts)
            host.Dispose();
        base.Dispose();
    }
}
