namespace Gears.Data.Tests;

/// <summary>
/// The contract every <see cref="IStorageProvider"/> keeps: exact round trips at chunk
/// boundaries, ranges, forward-only sources, listing in pages, idempotent deletes, refused
/// writes leaving nothing, and <see cref="StorageNotSupportedException"/> for what its
/// capabilities don't include. A provider's suite derives from it and adds its own tests.
/// </summary>
public abstract class StorageProviderTestsBase : IDisposable
{
    /// <summary>The storage under test, empty when the test starts.</summary>
    protected abstract IStorageProvider Storage { get; }

    /// <summary>An id that's well formed for the storage but names nothing.</summary>
    protected abstract string UnknownId { get; }

    /// <summary>A size the storage cuts content at (a chunk), for the boundary cases.</summary>
    protected virtual int Boundary => FileStorageSettings.DefaultChunkSize;

    /// <summary>The current test's cancellation token.</summary>
    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Deterministic pseudo-random content.</summary>
    protected static byte[] Content(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Writes content to the root.</summary>
    protected Task<StorageEntry> Write(byte[] content, string name = "test.bin", StorageWriteOptions? options = null)
        => Storage.WriteAsync(null, name, new MemoryStream(content), options, Token);

    /// <summary>Reads an entry's content (or a range of it) to the end, asynchronously.</summary>
    protected async Task<byte[]> Read(StorageEntry entry, ByteRange? range = null)
    {
        await using var stream = await Storage.OpenReadAsync(entry, range, Token);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Token);
        return copy.ToArray();
    }

    /// <summary>Every entry in the root, through every page.</summary>
    protected async Task<List<StorageEntry>> ListAll(int pageSize = IStorageProvider.DefaultPageSize)
    {
        List<StorageEntry> all = [];
        string? cursor = null;
        do
        {
            var page = await Storage.ListAsync(null, cursor, pageSize, Token);
            Assert.True(page.Entries.Count <= pageSize);
            all.AddRange(page.Entries);
            cursor = page.Cursor;
        }
        while (cursor != null);
        return all;
    }

    /// <summary>The sizes around <see cref="Boundary"/>, and a larger file.</summary>
    public static TheoryData<int> BoundarySizes => new()
    {
        0,
        1,
        FileStorageSettings.DefaultChunkSize - 1,
        FileStorageSettings.DefaultChunkSize,
        FileStorageSettings.DefaultChunkSize + 1,
        3_500_000
    };

    [Theory]
    [MemberData(nameof(BoundarySizes))]
    public async Task Write_Read_RoundTripsExactBytes(int size)
    {
        var content = Content(size, seed: size);

        var entry = await Write(content, $"file-{size}.bin");

        Assert.False(entry.IsFolder);
        Assert.Equal(size, entry.Size);
        Assert.Equal(content, await Read(entry));
    }

    [Fact]
    public async Task Read_Synchronously_RoundTrips()
    {
        var content = Content(Boundary * 2 + 77, seed: 5);
        var entry = await Write(content);

        using var stream = await Storage.OpenReadAsync(entry, null, Token);
        using var copy = new MemoryStream();
        var buffer = new byte[10_000];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            copy.Write(buffer, 0, read);

        Assert.Equal(content, copy.ToArray());
    }

    [Fact]
    public async Task Get_FindsWhatWasWritten()
    {
        var entry = await Write(Content(1234, 2), "found.bin");

        var found = await Storage.GetAsync(entry.Id, Token);

        Assert.NotNull(found);
        Assert.Equal(entry.Id, found!.Id);
        Assert.Equal(1234, found.Size);
        // A storage that doesn't keep hashes (a folder) gives one on writes only.
        if (found.Hash is not null)
            Assert.Equal(entry.Hash, found.Hash);
        Assert.Equal(entry.ETag, found.ETag);
    }

    [Fact]
    public async Task Get_NamesNothing_ReturnsNull()
    {
        Assert.Null(await Storage.GetAsync(UnknownId, Token));
        Assert.Null(await Storage.GetAsync("not an id at all \u0001", Token));
    }

    [Fact]
    public async Task Write_FromForwardOnlyStream_ComputesSize()
    {
        var content = Content(300_000, 3);

        var entry = await Storage.WriteAsync(null, "piped.bin", new ForwardOnlyStream(content), null, Token);

        Assert.Equal(content.Length, entry.Size);
        Assert.Equal(content, await Read(entry));
    }

    [Fact]
    public async Task Write_OfAnotherLength_IsRefused_AndKeepsNothing()
    {
        var before = await ListAll();

        await Assert.ThrowsAsync<FileStorageException>(() => Write(Content(100), options: new StorageWriteOptions { Length = 99 }));

        Assert.Equal(before.Count, (await ListAll()).Count);
    }

    [Fact]
    public async Task Write_Cancelled_KeepsNothing()
    {
        var before = await ListAll();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Storage.WriteAsync(null, "cancelled.bin", new MemoryStream(Content(100_000)), null, cancel.Token));

        Assert.Equal(before.Count, (await ListAll()).Count);
    }

    public static TheoryData<long, long?> Ranges(int boundary) => new()
    {
        { 0, 10 },
        { boundary - 5, 10 },
        { boundary, boundary },
        { 2L * boundary + 3, null },
        { 3L * boundary + 120, 100 },
        { 3L * boundary + 123, null },
        { 0, 0 }
    };

    /// <summary>The ranges, at the default chunk size.</summary>
    public static TheoryData<long, long?> DefaultRanges => Ranges(FileStorageSettings.DefaultChunkSize);

    [Theory]
    [MemberData(nameof(DefaultRanges))]
    public async Task Read_Range_ReturnsThatPart(long offset, long? length)
    {
        var content = Content(3 * Boundary + 123, 4);
        var entry = await Write(content);

        var part = await Read(entry, new ByteRange(offset, length));

        var expected = content.AsSpan((int)offset, (int)Math.Min(length ?? long.MaxValue, content.Length - offset)).ToArray();
        Assert.Equal(expected, part);
    }

    [Fact]
    public async Task Read_RangePastTheEnd_Throws()
    {
        var entry = await Write(Content(100));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Storage.OpenReadAsync(entry, new ByteRange(101), Token));
    }

    [Fact]
    public async Task Read_Range_SeeksWithinIt()
    {
        var content = Content(2 * Boundary + 50, 6);
        var entry = await Write(content);

        await using var stream = await Storage.OpenReadAsync(entry, new ByteRange(10), Token);
        Assert.SkipUnless(stream.CanSeek, "The storage's range streams don't seek.");
        Assert.Equal(content.Length - 10, stream.Length);
        var buffer = new byte[20];

        stream.Seek(Boundary, SeekOrigin.Begin);
        Assert.Equal(20, await stream.ReadAtLeastAsync(buffer, 20, cancellationToken: Token));
        Assert.Equal(content.AsSpan(10 + Boundary, 20).ToArray(), buffer);

        stream.Position = 0;
        Assert.Equal(20, await stream.ReadAtLeastAsync(buffer, 20, cancellationToken: Token));
        Assert.Equal(content.AsSpan(10, 20).ToArray(), buffer);

        stream.Seek(-5, SeekOrigin.End);
        Assert.Equal(5, await stream.ReadAtLeastAsync(buffer, 20, throwOnEndOfStream: false, cancellationToken: Token));
        Assert.Equal(content.AsSpan(content.Length - 5, 5).ToArray(), buffer.AsSpan(0, 5).ToArray());
    }

    [Fact]
    public async Task Delete_RemovesIt_AndAgainIsFine()
    {
        var keep = await Write(Content(1000, 1), "keep.bin");
        var drop = await Write(Content(600_000, 2), "drop.bin");

        await Storage.DeleteAsync(drop, Token);
        await Storage.DeleteAsync(drop, Token);

        Assert.Null(await Storage.GetAsync(drop.Id, Token));
        await Assert.ThrowsAnyAsync<FileStorageException>(() => Storage.OpenReadAsync(drop, null, Token));
        Assert.Equal(Content(1000, 1), await Read(keep));
    }

    [Fact]
    public async Task List_PagesThroughEverything()
    {
        List<string> written = [];
        for (var i = 0; i < 5; i++)
            written.Add((await Write(Content(10 + i, i), $"list-{i}.bin")).Id);

        var listed = await ListAll(pageSize: 2);

        Assert.Equal(listed.Count, listed.Select(e => e.Id).Distinct().Count());
        Assert.All(written, id => Assert.Contains(listed, e => e.Id == id));
    }

    [Fact]
    public async Task List_RefusesABadPageSize()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Storage.ListAsync(null, null, 0, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Storage.ListAsync(null, null, IStorageProvider.MaxPageSize + 1, Token));
    }

    [Fact]
    public async Task MissingCapabilities_AreRefused()
    {
        var entry = await Write(Content(10));
        var can = Storage.Capabilities;

        if (!can.HasFlag(StorageCapabilities.Folders))
            await Assert.ThrowsAsync<StorageNotSupportedException>(() => Storage.CreateFolderAsync(null, "folder", Token));
        if (!can.HasFlag(StorageCapabilities.Rename) && !can.HasFlag(StorageCapabilities.ServerMove))
            await Assert.ThrowsAsync<StorageNotSupportedException>(() => Storage.MoveAsync(entry, null, "renamed.bin", Token));
        if (!can.HasFlag(StorageCapabilities.ServerCopy))
            await Assert.ThrowsAsync<StorageNotSupportedException>(() => Storage.CopyAsync(entry, null, "copy.bin", Token));
        if (!can.HasFlag(StorageCapabilities.Changes))
            await Assert.ThrowsAsync<StorageNotSupportedException>(() => Storage.ChangesAsync(null, Token));
    }

    #region Folders (StorageCapabilities.Folders)
    private void RequireFolders() => Assert.SkipUnless(Storage.Capabilities.HasFlag(StorageCapabilities.Folders), "The storage has no folders.");

    [Fact]
    public async Task Folders_HoldFiles_AndListTheirOwn()
    {
        RequireFolders();
        var invoices = await Storage.CreateFolderAsync(null, "Invoices", Token);
        var year = await Storage.CreateFolderAsync(invoices.Id, "2026", Token);
        var march = await Storage.WriteAsync(year.Id, "march.pdf", new MemoryStream(Content(500, 1)), null, Token);
        await Write(Content(10), "top.txt");

        Assert.True(invoices.IsFolder);
        Assert.Equal("Invoices", invoices.Name);
        Assert.Equal(["2026"], (await Storage.ListAsync(invoices.Id, null, 10, Token)).Entries.Select(e => e.Name));
        Assert.Equal(["march.pdf"], (await Storage.ListAsync(year.Id, null, 10, Token)).Entries.Select(e => e.Name));
        Assert.Equal(["Invoices", "top.txt"], (await ListAll()).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.True((await Storage.GetAsync(year.Id, Token))!.IsFolder);
        Assert.Equal(Content(500, 1), await Read(march));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.CreateFolderAsync(null, "Invoices", Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.WriteAsync(year.Id, "march.pdf", new MemoryStream(Content(5)), null, Token));
    }

    [Fact]
    public async Task Write_Overwrite_ReplacesTheFile()
    {
        RequireFolders();
        var first = await Write(Content(100, 1), "same.bin");

        var second = await Storage.WriteAsync(null, "same.bin", new MemoryStream(Content(50, 2)), new StorageWriteOptions { Overwrite = true }, Token);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(Content(50, 2), await Read(second));
        Assert.Single(await ListAll());
    }

    [Fact]
    public async Task Move_Rename_AndCopy()
    {
        RequireFolders();
        var folder = await Storage.CreateFolderAsync(null, "Done", Token);
        var file = await Write(Content(300, 3), "draft.txt");

        var renamed = await Storage.MoveAsync(file, null, "final.txt", Token);
        var moved = await Storage.MoveAsync(renamed, folder.Id, null, Token);

        Assert.Equal("final.txt", moved.Name);
        // An id made from the path names nothing now; one the storage gives stays the file's, where it is now.
        var old = await Storage.GetAsync(file.Id, Token);
        if (moved.Id == file.Id)
            Assert.Equal((moved.Id, moved.Path, moved.Name), (old?.Id, old?.Path, old?.Name));
        else
            Assert.Null(old);
        Assert.Equal(Content(300, 3), await Read(moved));
        if (Storage.Capabilities.HasFlag(StorageCapabilities.ServerCopy))
        {
            var copy = await Storage.CopyAsync(moved, null, "copy.txt", Token);
            Assert.Equal(Content(300, 3), await Read(copy));
            Assert.Equal(Content(300, 3), await Read(moved));
            // A name that's taken is refused.
            await Assert.ThrowsAsync<FileStorageException>(() => Storage.MoveAsync(moved, null, "copy.txt", Token));
        }
    }

    [Fact]
    public async Task MovingAFolder_TakesItsContents()
    {
        RequireFolders();
        var outer = await Storage.CreateFolderAsync(null, "Outer", Token);
        var inner = await Storage.CreateFolderAsync(outer.Id, "Inner", Token);
        await Storage.WriteAsync(inner.Id, "deep.bin", new MemoryStream(Content(40, 4)), null, Token);
        var target = await Storage.CreateFolderAsync(null, "Target", Token);

        var moved = await Storage.MoveAsync(outer, target.Id, null, Token);

        var movedInner = (await Storage.ListAsync(moved.Id, null, 10, Token)).Entries.Single();
        var deep = (await Storage.ListAsync(movedInner.Id, null, 10, Token)).Entries.Single();
        Assert.Equal("deep.bin", deep.Name);
        Assert.Equal(Content(40, 4), await Read(deep));
        await Assert.ThrowsAnyAsync<FileStorageException>(() => Storage.MoveAsync(moved, movedInner.Id, null, Token));
    }

    [Fact]
    public async Task DeletingAFolder_DeletesWhatsInIt()
    {
        RequireFolders();
        var folder = await Storage.CreateFolderAsync(null, "Old", Token);
        await Storage.WriteAsync(folder.Id, "a.bin", new MemoryStream(Content(10)), null, Token);

        await Storage.DeleteAsync(folder, Token);

        Assert.Null(await Storage.GetAsync(folder.Id, Token));
        Assert.Empty(await ListAll());
    }
    #endregion

    #region Uploads in parts (StorageCapabilities.Multipart)
    /// <summary>The storage's uploads, skipping the test when it has none.</summary>
    protected IStorageUploads Uploads
    {
        get
        {
            Assert.SkipUnless(Storage.Capabilities.HasFlag(StorageCapabilities.Multipart) && Storage is IStorageUploads, "The storage doesn't take uploads in parts.");
            return (IStorageUploads)Storage;
        }
    }

    /// <summary>The part size the upload tests send: the storage's minimum, or a size of their own.</summary>
    private int PartSize(IStorageUploads uploads) => (int)Math.Max(uploads.MinimumPartSize, Boundary + 1000);

    [Fact]
    public async Task UploadInParts_ResumesAndSkipsWhatsReceived()
    {
        var uploads = Uploads;
        var size = PartSize(uploads);
        var content = Content(size * 2 + 1234, 5);
        var upload = await uploads.StartUploadAsync(null, "parts.bin", content.Length, Token);

        upload = await uploads.SendPartAsync(upload.Id, 0, new MemoryStream(content, 0, size), Token);
        Assert.Equal(size, upload.Received);
        // The answer was lost: the same part again, then one that overlaps it.
        upload = await uploads.SendPartAsync(upload.Id, 0, new MemoryStream(content, 0, size), Token);
        Assert.Equal(size, upload.Received);
        upload = await uploads.SendPartAsync(upload.Id, size / 2, new MemoryStream(content, size / 2, size + size / 2), Token);
        Assert.Equal(size / 2 + size + size / 2, upload.Received);
        await Assert.ThrowsAsync<FileStorageException>(() => uploads.SendPartAsync(upload.Id, upload.Received + 1, new MemoryStream(content, 0, 10), Token));
        Assert.Equal(upload.Received, (await uploads.GetUploadAsync(upload.Id, Token))!.Received);
        Assert.DoesNotContain(await ListAll(), e => e.Name == "parts.bin");

        var rest = (int)upload.Received;
        await uploads.SendPartAsync(upload.Id, rest, new MemoryStream(content, rest, content.Length - rest), Token);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
        var entry = await uploads.CompleteUploadAsync(upload.Id, new StorageWriteOptions { Length = content.Length }, sha, Token);

        Assert.Equal(content.Length, entry.Size);
        Assert.Equal(content, await Read(entry));
        Assert.Null(await uploads.GetUploadAsync(upload.Id, Token));
        Assert.Contains(await ListAll(), e => e.Id == entry.Id);
    }

    [Fact]
    public async Task UploadInParts_WithTheWrongHashOrLength_IsRefused()
    {
        var uploads = Uploads;
        var upload = await uploads.StartUploadAsync(null, "wrong.bin", 5000, Token);
        await uploads.SendPartAsync(upload.Id, 0, new MemoryStream(Content(5000, 6)), Token);

        await Assert.ThrowsAsync<FileStorageException>(() => uploads.CompleteUploadAsync(upload.Id, new StorageWriteOptions { Length = 5001 }, null, Token));
        Assert.Equal(5000, (await uploads.GetUploadAsync(upload.Id, Token))!.Received);
        await Assert.ThrowsAsync<FileStorageException>(() => uploads.CompleteUploadAsync(upload.Id, null, new string('0', 64), Token));

        // Left as it was, to be aborted, or ended; either way nothing's kept.
        if (await uploads.GetUploadAsync(upload.Id, Token) is { } left)
            Assert.Equal(5000, left.Received);
        await uploads.AbortUploadAsync(upload.Id, Token);
        await uploads.AbortUploadAsync(upload.Id, Token);
        Assert.Null(await uploads.GetUploadAsync(upload.Id, Token));
        Assert.Empty(await ListAll());
    }

    [Fact]
    public async Task UploadInParts_OfNothing_IsAnEmptyFile()
    {
        var uploads = Uploads;
        var upload = await uploads.StartUploadAsync(null, "empty.bin", 0, Token);

        var entry = await uploads.CompleteUploadAsync(upload.Id, null, null, Token);

        Assert.Equal(0, entry.Size);
        Assert.Empty(await Read(entry));
    }
    [Fact]
    public async Task UploadInParts_RefusesASmallPart_ThatIsntTheLast()
    {
        var uploads = Uploads;
        Assert.SkipUnless(uploads.MinimumPartSize > 1, "The storage takes parts of any size.");
        var upload = await uploads.StartUploadAsync(null, "small.bin", uploads.MinimumPartSize * 2, Token);

        await Assert.ThrowsAsync<FileStorageException>(() => uploads.SendPartAsync(upload.Id, 0, new MemoryStream(Content(1000)), Token));

        Assert.Equal(0, (await uploads.GetUploadAsync(upload.Id, Token))!.Received);
        await uploads.AbortUploadAsync(upload.Id, Token);
    }
    #endregion

    /// <inheritdoc/>
    public virtual void Dispose() => GC.SuppressFinalize(this);
}
