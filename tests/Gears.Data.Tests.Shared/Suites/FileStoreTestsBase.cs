using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// File storage through the provider and the file store: byte-exact round trips at chunk
/// boundaries, chunk bookkeeping, integrity checks, delete/update, metadata, async and
/// concurrent use. Chunk-level assertions apply to chunked stores (see <see cref="IsChunkedStore"/>).
/// </summary>
public abstract class FileStoreTestsBase : ProviderSuite
{
    /// <summary>Whether the provider stores files as <see cref="DataChunk"/> rows (see <see cref="ProviderTestHost.StoresFileChunks"/>).</summary>
    protected bool IsChunkedStore => Host.StoresFileChunks;

    /// <summary>Deterministic pseudo-random content.</summary>
    protected static byte[] Content(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    protected static FileRecord NewFile(byte[] content, string name = "test.bin")
        => FileRecord.FromStream(new MemoryStream(content), name);

    protected static byte[] ReadAll(FileRecord record)
    {
        Assert.NotNull(record.Stream);
        using var copy = new MemoryStream();
        record.Stream!.Position = 0;
        record.Stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Opens the file store as a data source over the file-storage records.</summary>
    protected IDataSource<IFileStorage, Key> OpenStorage()
        => (IDataSource<IFileStorage, Key>)Host.OpenFileStore();

    protected List<DataChunk> Chunks(Key storageId)
    {
        using var db = OpenStorage();
        return db.Query<DataChunk>(q => q.Where(c => c.StorageId == storageId).OrderBy(c => c.Order).ToList()).ToList();
    }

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
    public void Upload_Download_RoundTripsExactBytes(int size)
    {
        var content = Content(size, seed: size);
        var record = Host.Provider.Upload(NewFile(content, $"file-{size}.bin"));

        Assert.False(record.Id.IsNull);
        Assert.Equal(size, record.Size);
        Assert.Equal(content, ReadAll(Host.Provider.Download(record.Id)));

        if (!IsChunkedStore)
            return;
        var chunkSize = Host.Settings.FileStorage.ChunkSize;
        var chunks = Chunks(record.StorageId);
        Assert.Equal((size + chunkSize - 1) / chunkSize, chunks.Count);
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.Order));
        Assert.All(chunks.SkipLast(1), c => Assert.Equal(chunkSize, c.Data.Length));
    }

    [Fact]
    public void Upload_WithSmallChunks_SavesInBatches()
    {
        var host = NewHost(s =>
        {
            s.FileStorage.ChunkSize = FileStorageSettings.MinChunkSize;
            s.FileStorage.ChunksPerSave = 4;
        });
        var content = Content(100 * 1024 + 17);

        var record = host.Provider.Upload(NewFile(content));

        Assert.Equal(content, ReadAll(host.Provider.Download(record.Id)));
        if (IsChunkedStore)
            Assert.True(host.Log.At(LogLevel.Debug).Count(e => e.Message.StartsWith("Saved chunks", StringComparison.Ordinal)) >= 25);
    }

    [Fact]
    public void Upload_FromNonSeekableStream_ComputesSize()
    {
        var content = Content(300_000);
        var record = Host.Provider.Upload(new FileRecord
        {
            FileName = "piped.bin",
            MimeType = "application/octet-stream",
            Stream = new ForwardOnlyStream(content)
        });

        Assert.Equal(content.Length, record.Size);
        Assert.Equal(content, ReadAll(Host.Provider.Download(record.Id)));
    }

    [Fact]
    public void Upload_WithoutStream_Throws()
    {
        Assert.ThrowsAny<TernaryDataException>(() => Host.Provider.Upload(new FileRecord { FileName = "empty" }));
    }

    [Fact]
    public void Upload_LogsThroughput()
    {
        Host.Provider.Upload(NewFile(Content(64 * 1024)));
        Assert.Contains(Host.Log.At(LogLevel.Information), e => e.Message.StartsWith("Uploaded", StringComparison.Ordinal) && e.Message.Contains("MB/s"));
    }

    [Fact]
    public void Metadata_RoundTrips()
    {
        var owner = Host.Provider.Insert(new Note { Sequence = 1, Text = "owner" });
        var file = NewFile(Content(10), "headshot.png")
            .AddMetaData(owner)
            .AddMetadata("Position", "Boss");

        var record = Host.Provider.Upload(file);
        var fetched = Host.Provider.FetchFile(record.Id);

        Assert.Equal("image/png", fetched.MimeType);
        Assert.Equal("headshot.png", fetched.FileName);
        Assert.Equal("Boss", fetched.Metadata["Position"]);
        Assert.Equal(nameof(Note), fetched.Metadata[owner.Id]);
    }

    [Fact]
    public void Upload_StampsUploadedAt_AndKeepsDetails()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var file = NewFile(Content(10), "report.pdf");
        file.UploadedBy = "user-1";
        file.Tags = new StorageTags(["Tax", " 2026 ", "tax", ""]);

        var record = Host.Provider.Upload(file);
        var fetched = Host.Provider.FetchFile(record.Id);

        Assert.Equal(StorageStatus.None, fetched.Status);
        Assert.NotNull(fetched.UploadedAt);
        // LiteDB reads dates back as local time (the same moment); relational stores without a kind (UTC as written).
        var uploaded = fetched.UploadedAt!.Value;
        uploaded = uploaded.Kind == DateTimeKind.Local ? uploaded.ToUniversalTime() : DateTime.SpecifyKind(uploaded, DateTimeKind.Utc);
        Assert.InRange(uploaded, before, DateTime.UtcNow.AddSeconds(1));
        Assert.Equal("user-1", fetched.UploadedBy);
        Assert.Equal(["Tax", "2026"], fetched.Tags);
        Assert.Null(fetched.DeletedAt);
    }

    [Fact]
    public void Folders_AreStored_AndFilesAndFoldersSayWhichFolderTheyAreIn()
    {
        var uploaded = new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);
        var top = new FolderRecord { Name = "Invoices", UploadedBy = "user-1", UploadedAt = uploaded, Tags = new StorageTags(["Tax", " tax "]) };
        top.AddMetadata("Owner", "Finance");
        using (var db = OpenStorage())
            db.Insert(top);
        var inner = new FolderRecord { Name = "2026", ParentFolder = top, Status = StorageStatus.Attached };
        using (var db = OpenStorage())
            db.Insert(inner);
        Assert.Equal(top.Id, inner.ParentFolderId);

        var file = NewFile(Content(10), "march.pdf");
        file.ParentFolder = inner;
        var record = Host.Provider.Upload(file);

        using (var db = OpenStorage())
        {
            var fetchedTop = db.Fetch<FolderRecord>(top.Id);
            Assert.Equal("Invoices", fetchedTop.Name);
            Assert.Null(fetchedTop.ParentFolderId);
            Assert.Null(fetchedTop.ParentFolder);
            Assert.Equal(["Tax"], fetchedTop.Tags);
            Assert.Equal("Finance", fetchedTop.Metadata["Owner"]);
            Assert.Equal("user-1", fetchedTop.UploadedBy);
            Assert.NotNull(fetchedTop.UploadedAt);
            Assert.Equal(StorageStatus.None, fetchedTop.Status);
            Assert.False(fetchedTop.IsDeleted);
            // Who made it and when, as for any record.
            Assert.False(string.IsNullOrEmpty(fetchedTop.Version.CreatedBy));

            var fetchedInner = db.Fetch<FolderRecord>(inner.Id);
            Assert.Equal(top.Id, fetchedInner.ParentFolderId);
            Assert.Equal(StorageStatus.Attached, fetchedInner.Status);
            // Not stored: only its key is.
            Assert.Null(fetchedInner.ParentFolder);
        }
        var fetchedFile = Host.Provider.FetchFile(record.Id);
        Assert.Equal(inner.Id, fetchedFile.ParentFolderId);
        Assert.Null(fetchedFile.ParentFolder);

        // Taking it out of the folder.
        fetchedFile.ParentFolder = null;
        Assert.Null(fetchedFile.ParentFolderId);
    }

    [Fact]
    public void HideFile_HidesUntilRestored_AndKeepsContent()
    {
        var keep = Host.Provider.Upload(NewFile(Content(100, 1), "keep.bin"));
        var hide = Host.Provider.Upload(NewFile(Content(200, 2), "hide.bin"));
        using var store = Host.OpenFileStore();

        var hidden = store.HideFile(hide.Id, "user-2");

        Assert.True(hidden.IsDeleted);
        Assert.Equal("user-2", hidden.DeletedBy);
        Assert.NotNull(hidden.DeletedAt);
        Assert.DoesNotContain(store.ListFiles(), f => f.Id == hide.Id);
        Assert.Contains(store.ListFiles(), f => f.Id == keep.Id);
        Assert.Contains(store.ListFiles(includeDeleted: true), f => f.Id == hide.Id && f.IsDeleted);
        Assert.Equal(Content(200, 2), ReadAll(Host.Provider.Download(hide.Id)));

        var restored = store.RestoreFile(hide.Id);

        Assert.Equal(StorageStatus.None, restored.Status);
        Assert.Null(restored.DeletedAt);
        Assert.Null(restored.DeletedBy);
        Assert.Contains(store.ListFiles(), f => f.Id == hide.Id);
    }

    [Fact]
    public void HideFile_KeepsOtherFlags_ForTheRestore()
    {
        var file = NewFile(Content(10));
        file.Status = StorageStatus.Orphaned;
        var record = Host.Provider.Upload(file);
        using var store = Host.OpenFileStore();

        Assert.Equal(StorageStatus.Orphaned | StorageStatus.Deleted, store.HideFile(record.Id).Status);
        Assert.Equal(StorageStatus.Orphaned, store.RestoreFile(record.Id).Status);
    }

    [Fact]
    public void SetTags_ReplacesTags_WithoutChangingContent()
    {
        var record = Host.Provider.Upload(NewFile(Content(50, 3)));
        using var store = Host.OpenFileStore();

        store.SetTags(record.Id, ["Invoice", "invoice", " Customer "]);

        var fetched = store.FetchFileRecord(record.Id);
        Assert.Equal(["Invoice", "Customer"], fetched.Tags);
        Assert.True(fetched.Tags.Has("customer"));
        Assert.Equal(Content(50, 3), ReadAll(Host.Provider.Download(record.Id)));
    }

    [Fact]
    public void UpdateTables_AddsColumnsAnOlderFileStoreLacks()
    {
        if (Host.FileStoreBuilder is null)
            return;
        var record = Host.Provider.Upload(NewFile(Content(30, 4), "old.bin"));
        using (var store = Host.OpenFileStore())
        {
            // A store made before the record gained these columns. Only relational stores have columns.
            if (store is not Microsoft.EntityFrameworkCore.DbContext db || !Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.IsRelational(db.Database))
                return;
            var table = db.Model.FindEntityType(typeof(FileRecord))!;
            var sql = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(db);
            var name = sql.DelimitIdentifier(Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableName(table)!,
                Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(table));
            foreach (var column in new[] { nameof(FileRecord.Status), nameof(FileRecord.Tags), nameof(FileRecord.DeletedAt) })
                Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(db.Database,
                    $"ALTER TABLE {name} DROP COLUMN {sql.DelimitIdentifier(column)}");
        }

        var result = Host.FileStoreBuilder.UpdateTables();

        Assert.True(result.IsSuccess, result.Message);
        Assert.Contains("missing columns", result.Message);
        var fetched = Host.Provider.FetchFile(record.Id);
        Assert.Equal(StorageStatus.None, fetched.Status);
        Assert.Empty(fetched.Tags);
        Assert.Null(fetched.DeletedAt);
        Assert.Equal(Content(30, 4), ReadAll(Host.Provider.Download(record.Id)));
        var again = Host.FileStoreBuilder.UpdateTables();
        Assert.True(again.IsSuccess, again.Message);
        Assert.DoesNotContain("missing columns", again.Message);
    }

    [Fact]
    public void DeleteFile_RemovesRecordAndContent()
    {
        var keep = Host.Provider.Upload(NewFile(Content(1000, 1), "keep.bin"));
        var drop = Host.Provider.Upload(NewFile(Content(600_000, 2), "drop.bin"));

        Host.Provider.DeleteFile(drop.Id);

        Assert.ThrowsAny<Exception>(() => Host.Provider.Download(drop.Id));
        Assert.Equal(Content(1000, 1), ReadAll(Host.Provider.Download(keep.Id)));
        if (!IsChunkedStore)
            return;
        Assert.Empty(Chunks(drop.StorageId));
        using var db = OpenStorage();
        Assert.Null(db.Query<StorageItem>(q => q.FirstOrDefault(s => s.Id == drop.StorageId)));
    }

    [Fact]
    public void UpdateFile_Replace_SwapsContentAndRemovesOld()
    {
        var record = Host.Provider.Upload(NewFile(Content(400_000, 1)));
        var oldStorage = record.StorageId;

        var updated = Host.Provider.Download(record.Id);
        updated.Stream = new MemoryStream(Content(50_000, 2));
        updated = Host.Provider.UpdateFile(updated, replaceExisting: true);

        Assert.Equal(record.Id, updated.Id);
        Assert.Equal(50_000, updated.Size);
        Assert.Equal(Content(50_000, 2), ReadAll(Host.Provider.Download(record.Id)));
        if (IsChunkedStore)
            Assert.Empty(Chunks(oldStorage));
    }

    [Fact]
    public void UpdateFile_Keep_StoresNewCopy()
    {
        var original = Host.Provider.Upload(NewFile(Content(1000, 1)));

        var copy = Host.Provider.Download(original.Id);
        copy.Stream = new MemoryStream(Content(2000, 2));
        copy = Host.Provider.UpdateFile(copy, replaceExisting: false);

        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(Content(1000, 1), ReadAll(Host.Provider.Download(original.Id)));
        Assert.Equal(Content(2000, 2), ReadAll(Host.Provider.Download(copy.Id)));
    }

    [Fact]
    public void Download_DetectsTamperedContent()
    {
        if (!IsChunkedStore)
            return;
        var record = Host.Provider.Upload(NewFile(Content(10_000)));
        using (var db = OpenStorage())
        {
            var chunk = db.Query<DataChunk>(q => q.First(c => c.StorageId == record.StorageId))!;
            chunk.Data[0] ^= 0xFF;
            db.Update(chunk);
        }

        Assert.Throws<FileStorageException>(() => Host.Provider.Download(record.Id));
    }

    [Fact]
    public void Download_DetectsMissingChunk()
    {
        if (!IsChunkedStore)
            return;
        var host = NewHost(s => s.FileStorage.ChunkSize = FileStorageSettings.MinChunkSize);
        var record = host.Provider.Upload(NewFile(Content(10_000)));
        using (var db = (IDataSource<IFileStorage, Key>)host.OpenFileStore())
        {
            var chunk = db.Query<DataChunk>(q => q.First(c => c.StorageId == record.StorageId && c.Order == 3))!;
            db.Delete(chunk);
        }

        var ex = Assert.Throws<FileStorageException>(() => host.Provider.Download(record.Id));
        Assert.Contains("chunk", ex.Message);
    }

    [Fact]
    public async Task FileStore_AsyncOperations_RoundTrip()
    {
        var content = Content(700_000);
        FileRecord record;
        using (var store = Host.OpenFileStore())
            record = await store.UploadAsync(NewFile(content), Token);

        using (var store = Host.OpenFileStore())
            Assert.Equal(content, ReadAll(await store.DownloadAsync(record.Id, Token)));

        using (var store = Host.OpenFileStore())
        {
            var update = await store.DownloadAsync(record.Id, Token);
            update.Stream = new MemoryStream(Content(5, 9));
            await store.UpdateFileAsync(update, true, Token);
        }

        using (var store = Host.OpenFileStore())
            Assert.Equal(Content(5, 9), ReadAll(await store.DownloadAsync(record.Id, Token)));

        using (var store = Host.OpenFileStore())
            await store.DeleteFileAsysnc(record.Id, Token);

        using (var store = Host.OpenFileStore())
            await Assert.ThrowsAnyAsync<Exception>(() => store.DownloadAsync(record.Id, Token));
    }

    [Fact]
    public async Task ParallelUploads_AllRoundTrip()
    {
        var provider = Host.Provider;
        var uploads = Enumerable.Range(1, 4)
            .Select(i => Task.Run(() => (Seed: i, Record: provider.Upload(NewFile(Content(512 * 1024, i), $"parallel-{i}.bin"))), Token))
            .ToList();
        var results = await Task.WhenAll(uploads);

        foreach (var (seed, record) in results)
            Assert.Equal(Content(512 * 1024, seed), ReadAll(provider.Download(record.Id)));
    }
}
