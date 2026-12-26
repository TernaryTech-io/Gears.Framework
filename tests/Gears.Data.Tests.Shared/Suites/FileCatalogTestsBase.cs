using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// The file catalog over a provider's file store. It covers the Database storage and a connected
/// storage with folders (<see cref="MemoryStorageProvider"/>, named <c>Share</c>):
/// - uploads, listings and reads;
/// - renames and moves that keep the id;
/// - folder moves that bring their contents' storage ids along;
/// - delete, restore and purge;
/// - details and links (with Attached and Orphaned);
/// - events, rules, and upgrading an older store.
/// </summary>
public abstract class FileCatalogTestsBase : ProviderSuite, IDisposable
{
    /// <summary>The connected storage's name.</summary>
    protected const string Share = "Share";

    /// <summary>The folder storage's name: a temp folder, which takes uploads in parts.</summary>
    protected const string Disk = "Disk";

    private FileCatalog? _catalog;
    private PathStorageProvider? _disk;

    /// <summary>The connected storage, in memory.</summary>
    protected MemoryStorageProvider Memory { get; } = new();

    /// <summary>The folder <see cref="Disk"/> is over.</summary>
    protected string DiskRoot { get; } = Path.Combine(Path.GetTempPath(), "gears-catalog-" + Guid.NewGuid().ToString("N"));

    /// <summary>The folder storage.</summary>
    protected PathStorageProvider DiskStorage => _disk ??= new PathStorageProvider(DiskRoot, new PathStorageOptions { CreateRoot = true });

    /// <summary>A catalog over <see cref="ProviderSuite.Host"/>'s file store, with the Database and <see cref="Share"/>.</summary>
    protected FileCatalog Catalog => _catalog ??= CatalogWith(null);

    /// <summary>A catalog over the host's file store with these rules.</summary>
    protected FileCatalog CatalogWith(IFileRules? rules, TimeSpan? uploadLifetime = null, IFileTypeRules? typeRules = null, bool readOnlyShare = false,
        IReadOnlyList<TimeSpan>? cleanupDelays = null)
    {
        Assert.SkipUnless(Host.HasFileStore, $"{Host.ProviderName} has no file store.");
        return new FileCatalog(Host.OpenFileStore, [new CatalogStorage(Share, Memory) { ReadOnly = readOnlyShare }, new CatalogStorage(Disk, DiskStorage)], rules)
        {
            UploadLifetime = uploadLifetime ?? TimeSpan.FromHours(24),
            TypeRules = typeRules,
            CleanupDelays = cleanupDelays ?? [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromDays(1)]
        };
    }

    /// <inheritdoc cref="IDisposable.Dispose"/>
    public new void Dispose()
    {
        try
        {
            if (Directory.Exists(DiskRoot))
                Directory.Delete(DiskRoot, recursive: true);
        }
        catch (IOException)
        {
        }
        base.Dispose();
    }

    /// <summary>Deterministic pseudo-random content.</summary>
    protected static byte[] Content(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Uploads content through the catalog.</summary>
    protected Task<FileRecord> Upload(byte[] content, string name = "test.bin", string? storage = null, Key? folder = null, string? by = "user-1")
        => Catalog.UploadAsync(new FileUpload { FileName = name, Content = new MemoryStream(content), Storage = storage, FolderId = folder, By = by }, Token);

    /// <summary>Reads a file whole through the catalog.</summary>
    protected async Task<byte[]> Read(Key id, ByteRange? range = null)
    {
        var opened = await Catalog.OpenAsync(id, range, "reader", Token);
        await using var stream = opened.Content;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Token);
        return copy.ToArray();
    }

    /// <summary>Every item in a folder, through every page.</summary>
    protected async Task<List<CatalogItem>> ListAll(string? storage, Key? folder, bool includeDeleted = false, int pageSize = 500)
    {
        List<CatalogItem> all = [];
        string? cursor = null;
        do
        {
            var page = await Catalog.ListAsync(storage, folder, includeDeleted, cursor, pageSize, Token);
            Assert.True(page.Items.Count <= pageSize);
            all.AddRange(page.Items);
            cursor = page.Cursor;
        }
        while (cursor != null);
        return all;
    }

    private async Task<List<string>> Actions(Key id) => [.. (await Catalog.EventsAsync(id, Token)).Select(e => e.Action)];

    [Fact]
    public async Task Upload_ToTheDatabase_RecordsIt_AndReadsBack()
    {
        var content = Content(300_000, 1);

        var file = await Upload(content, "report.pdf");

        Assert.Null(file.Storage);
        Assert.Equal(file.StorageId.ToString(), file.ExternalId);
        Assert.Null(file.Path);
        Assert.Equal(300_000, file.Size);
        Assert.Equal("application/pdf", file.MimeType);
        Assert.Equal("user-1", file.UploadedBy);
        Assert.StartsWith("sha256:", file.Hash);
        Assert.NotNull(file.LastSeenAt);
        Assert.Equal(content, await Read(file.Id));
        Assert.Equal(content.AsSpan(10, 20).ToArray(), await Read(file.Id, new ByteRange(10, 20)));
        // The range isn't recorded as a download; the whole read is.
        Assert.Equal([FileEventActions.Uploaded, FileEventActions.Downloaded], await Actions(file.Id));
    }

    [Fact]
    public async Task FilesUploadedTheOldWay_AreInTheCatalog()
    {
        var record = Host.Provider.Upload(FileRecord.FromStream(new MemoryStream(Content(5000, 2)), "old.txt"));

        var listed = await ListAll(null, null);

        Assert.Contains(listed, i => i.File?.Id == record.Id);
        Assert.Equal(Content(5000, 2), await Read(record.Id));
    }

    [Fact]
    public async Task Listing_GivesFoldersFirst_ThenFiles_ByName_InPages()
    {
        var b = await Catalog.CreateFolderAsync(null, null, "B folder", "user-1", Token);
        var a = await Catalog.CreateFolderAsync(null, null, "A folder", "user-1", Token);
        foreach (var name in new[] { "d.txt", "c.txt", "e.txt" })
            await Upload(Content(10), name);
        var inside = await Upload(Content(10), "inside.txt", folder: a.Id);

        var root = await ListAll(null, null, pageSize: 2);

        Assert.Equal(["A folder", "B folder", "c.txt", "d.txt", "e.txt"], root.Select(i => i.Name));
        Assert.True(root[0].Folder != null && root[2].File != null);
        Assert.Equal([inside.Id], (await ListAll(null, a.Id)).Select(i => i.Id));
        Assert.Empty(await ListAll(null, b.Id));
        Assert.Equal(a.Id, inside.ParentFolderId);
    }

    [Fact]
    public async Task ConnectedStorage_MirrorsFolders_AndFiles()
    {
        var invoices = await Catalog.CreateFolderAsync(Share, null, "Invoices", "user-1", Token);
        var content = Content(2000, 3);

        var file = await Upload(content, "march.pdf", Share, invoices.Id);

        Assert.Equal("/Invoices", invoices.ExternalId);
        Assert.Equal(Share, file.Storage);
        Assert.Equal("/Invoices/march.pdf", file.ExternalId);
        Assert.Equal("/Invoices/march.pdf", file.Path);
        Assert.False(file.StorageId.IsNull);
        Assert.Equal(content, Memory.ContentAt("/Invoices/march.pdf"));
        Assert.Equal(content, await Read(file.Id));
        // Each storage lists its own.
        Assert.DoesNotContain(await ListAll(null, null), i => i.Id == invoices.Id);
        Assert.Contains(await ListAll(Share, null), i => i.Id == invoices.Id);
    }

    [Fact]
    public async Task Folders_BelongToTheirStorage()
    {
        var database = await Catalog.CreateFolderAsync(null, null, "Here", null, Token);

        await Assert.ThrowsAsync<FileStorageException>(() => Upload(Content(10), "x.bin", Share, database.Id));
        await Assert.ThrowsAsync<FileStorageException>(() => Upload(Content(10), "x.bin", "Nowhere"));
        await Assert.ThrowsAsync<FileStorageException>(() => Upload(Content(10), "a/b.bin"));
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.CreateFolderAsync(null, null, "..", null, Token));
    }

    [Fact]
    public async Task RenameAndMove_KeepTheId_AndTheLinks()
    {
        var file = await Upload(Content(100, 4), "draft.docx");
        var folder = await Catalog.CreateFolderAsync(null, null, "Final", null, Token);
        await Catalog.LinkAsync(file.Id, "Project", "1042", null, "user-1", Token);

        var renamed = (FileRecord)await Catalog.RenameAsync(file.Id, "final.docx", "user-2", Token);
        var moved = (FileRecord)await Catalog.MoveAsync(file.Id, folder.Id, "user-2", Token);

        Assert.Equal(file.Id, renamed.Id);
        Assert.Equal("final.docx", moved.FileName);
        Assert.Equal(folder.Id, moved.ParentFolderId);
        Assert.Equal(file.StorageId, moved.StorageId);
        Assert.Single(await Catalog.LinksOfFileAsync(file.Id, Token));
        Assert.Equal(Content(100, 4), await Read(file.Id));
        var events = await Catalog.EventsAsync(file.Id, Token);
        Assert.Contains(events, e => e.Action == FileEventActions.Renamed && e.Detail == "draft.docx → final.docx" && e.By == "user-2");
        Assert.Contains(events, e => e.Action == FileEventActions.Moved && e.Detail == "Final/final.docx");
    }

    [Fact]
    public async Task MovingAFolder_InAConnectedStorage_BringsItsContentsAlong()
    {
        var projects = await Catalog.CreateFolderAsync(Share, null, "Projects", null, Token);
        var p1 = await Catalog.CreateFolderAsync(Share, projects.Id, "P1", null, Token);
        var drawings = await Catalog.CreateFolderAsync(Share, p1.Id, "Drawings", null, Token);
        var plan = await Upload(Content(300, 5), "plan.dwg", Share, drawings.Id);
        var archive = await Catalog.CreateFolderAsync(Share, null, "Archive", null, Token);

        await Catalog.RenameAsync(p1.Id, "Project 1", null, Token);
        await Catalog.MoveAsync(p1.Id, archive.Id, null, Token);

        var movedPlan = (await Catalog.GetFileAsync(plan.Id, Token))!;
        Assert.Equal("/Archive/Project 1/Drawings/plan.dwg", movedPlan.ExternalId);
        Assert.Equal("/Archive/Project 1/Drawings", (await Catalog.GetFolderAsync(drawings.Id, Token))!.ExternalId);
        Assert.Contains("/Archive/Project 1/Drawings/plan.dwg", Memory.Paths);
        Assert.Equal(Content(300, 5), await Read(plan.Id));
    }

    [Fact]
    public async Task AFolder_CantGoInsideItself()
    {
        var outer = await Catalog.CreateFolderAsync(null, null, "Outer", null, Token);
        var inner = await Catalog.CreateFolderAsync(null, outer.Id, "Inner", null, Token);

        var ex = await Assert.ThrowsAsync<FileRuleException>(() => Catalog.MoveAsync(outer.Id, inner.Id, null, Token));
        Assert.Equal(FileRuleRefusal.Conflict, ex.Refusal);
    }

    [Fact]
    public async Task Delete_Hides_Restore_BringsBack_Purge_RemovesForGood()
    {
        var file = await Upload(Content(1000, 6), "gone.bin");
        await Catalog.LinkAsync(file.Id, "Ticket", "7", "Attachments", null, Token);

        var hidden = await Catalog.DeleteAsync(file.Id, "user-3", Token);
        Assert.True(hidden.IsDeleted);
        Assert.DoesNotContain(await ListAll(null, null), i => i.Id == file.Id);
        Assert.Contains(await ListAll(null, null, includeDeleted: true), i => i.Id == file.Id);

        var restored = await Catalog.RestoreAsync(file.Id, null, Token);
        Assert.False(restored.IsDeleted);
        Assert.Equal(StorageStatus.Attached, restored.Status);

        await Catalog.PurgeAsync(file.Id, "user-3", Token);
        Assert.Null(await Catalog.GetFileAsync(file.Id, Token));
        Assert.Empty(await Catalog.LinksOfRecordAsync("Ticket", "7", Token));
        Assert.Null(await new DatabaseStorageProvider(Host.OpenFileStore).GetAsync(file.StorageId.ToString(), Token));
        // What happened to it is kept.
        Assert.Equal(FileEventActions.Purged, (await Actions(file.Id))[^1]);
    }

    [Fact]
    public async Task Purge_RefusesAFolderThatIsntEmpty_AndRemovesAConnectedOne()
    {
        var folder = await Catalog.CreateFolderAsync(Share, null, "Full", null, Token);
        var file = await Upload(Content(10), "x.bin", Share, folder.Id);

        var ex = await Assert.ThrowsAsync<FileRuleException>(() => Catalog.PurgeAsync(folder.Id, null, Token));
        Assert.Equal(FileRuleRefusal.Conflict, ex.Refusal);

        await Catalog.PurgeAsync(file.Id, null, Token);
        await Catalog.PurgeAsync(folder.Id, null, Token);
        Assert.DoesNotContain("/Full", Memory.Paths);
        Assert.Null(await Catalog.GetFolderAsync(folder.Id, Token));
    }

    [Fact]
    public async Task Details_TagsMetadataAndFileType()
    {
        var file = await Upload(Content(10), "contract.pdf");

        await Catalog.SetTagsAsync(file.Id, ["Legal", "legal", " 2026 "], null, Token);
        await Catalog.SetMetadataAsync(file.Id, new Dictionary<string, string?> { ["Counterparty"] = "Acme", ["Draft"] = "yes" }, null, Token);
        await Catalog.SetMetadataAsync(file.Id, new Dictionary<string, string?> { ["Draft"] = null }, null, Token);
        await Catalog.SetFileTypeAsync(file.Id, "Contract", null, Token);

        var fetched = (await Catalog.GetFileAsync(file.Id, Token))!;
        Assert.Equal(["Legal", "2026"], fetched.Tags);
        Assert.Equal("Acme", fetched.Metadata["Counterparty"]);
        Assert.False(fetched.Metadata.ContainsKey("Draft"));
        Assert.Equal("Contract", fetched.FileType);

        await Catalog.SetFileTypeAsync(file.Id, " ", null, Token);
        Assert.Null((await Catalog.GetFileAsync(file.Id, Token))!.FileType);

        var folder = await Catalog.CreateFolderAsync(null, null, "Typed?", null, Token);
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.SetFileTypeAsync(folder.Id, "Contract", null, Token));
    }

    [Fact]
    public async Task Links_AttachAndOrphan()
    {
        var file = await Upload(Content(10), "drawing.dwg");
        var other = await Upload(Content(10), "other.dwg");

        var link = await Catalog.LinkAsync(file.Id, "Project", "1042", null, "user-1", Token);
        var again = await Catalog.LinkAsync(file.Id, "Project", "1042", null, "user-2", Token);
        await Catalog.LinkAsync(file.Id, "Customer", "77", "Drawings", null, Token);
        await Catalog.LinkAsync(other.Id, "Project", "1042", "Drawings", null, Token);

        Assert.Equal(link.Id, again.Id);
        Assert.Equal(StorageStatus.Attached, (await Catalog.GetFileAsync(file.Id, Token))!.Status);
        Assert.Equal(2, (await Catalog.LinksOfFileAsync(file.Id, Token)).Count);
        Assert.Equal([file.Id, other.Id], (await Catalog.LinksOfRecordAsync("Project", "1042", Token)).Select(l => l.FileId));

        Assert.True(await Catalog.UnlinkAsync(file.Id, "Project", "1042", null, null, Token));
        Assert.Equal(StorageStatus.Attached, (await Catalog.GetFileAsync(file.Id, Token))!.Status);
        Assert.True(await Catalog.UnlinkAsync(file.Id, "Customer", "77", "Drawings", null, Token));
        Assert.Equal(StorageStatus.Orphaned, (await Catalog.GetFileAsync(file.Id, Token))!.Status);
        Assert.False(await Catalog.UnlinkAsync(file.Id, "Customer", "77", "Drawings", null, Token));

        Assert.Equal([FileEventActions.Uploaded, FileEventActions.Linked, FileEventActions.Linked, FileEventActions.Unlinked, FileEventActions.Unlinked],
            await Actions(file.Id));
    }

    [Fact]
    public async Task ReadOnlyStorage_RefusesWrites_ButTakesDetails()
    {
        var folder = await Catalog.CreateFolderAsync(Share, null, "Docs", null, Token);
        var file = await Upload(Content(10, 7), "a.txt", Share, folder.Id);
        var readOnly = CatalogWith(FileRules.ReadOnly(Share));
        var before = Memory.Paths;

        var upload = await Assert.ThrowsAsync<FileRuleException>(() => readOnly.UploadAsync(
            new FileUpload { FileName = "b.txt", Content = new MemoryStream(Content(10)), Storage = Share }, Token));
        Assert.Equal(FileRuleRefusal.Forbidden, upload.Refusal);
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.RenameAsync(file.Id, "c.txt", null, Token));
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.CreateFolderAsync(Share, null, "New", null, Token));
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.ReplaceContentAsync(file.Id, new MemoryStream(Content(5)), null, Token));
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.PurgeAsync(file.Id, null, Token));

        await readOnly.SetTagsAsync(file.Id, ["Reviewed"], null, Token);
        await readOnly.LinkAsync(file.Id, "Project", "9", null, null, Token);
        await readOnly.DeleteAsync(file.Id, null, Token);
        await readOnly.RestoreAsync(file.Id, null, Token);
        await using (var opened = (await readOnly.OpenAsync(file.Id, null, null, Token)).Content)
            Assert.Equal(10, opened.Length);

        Assert.Equal(before, Memory.Paths);
        Assert.Equal(["Reviewed"], (await Catalog.GetFileAsync(file.Id, Token))!.Tags);
        // Allows says what the rules would let through, without making the change.
        Assert.False(readOnly.Allows(new FileChange(FileAction.CreateFolder, Share, null, null, "u")));
        Assert.False(readOnly.Allows(new FileChange(FileAction.Rename, Share, file, null, "u")));
        Assert.True(readOnly.Allows(new FileChange(FileAction.Delete, Share, file, null, "u")));
        Assert.True(readOnly.Allows(new FileChange(FileAction.CreateFolder, "", null, null, "u")));
        // The Database storage isn't read-only here.
        await readOnly.UploadAsync(new FileUpload { FileName = "fine.txt", Content = new MemoryStream(Content(3)) }, Token);
    }

    [Fact]
    public async Task Rules_HideFilesByType_AndSeeTheTypeAFileIsGetting()
    {
        // Gears-File-Storage-Plan S6b step 1: a caller who sees Contracts and Unclassified files in the Database.
        Task<FileRecord> Typed(string name, string? type)
            => Catalog.UploadAsync(new FileUpload { FileName = name, Content = new MemoryStream(Content(10)), FileType = type }, Token);
        var contract = await Typed("a-contract.pdf", "Contract");
        var invoice = await Typed("b-invoice.pdf", "Invoice");
        var loose = await Typed("c-loose.txt", null);
        var shared = await Upload(Content(10), "d-shared.pdf", Share);
        await Catalog.SetFileTypeAsync(shared.Id, "Invoice", null, Token);
        foreach (var file in new[] { contract, invoice })
            await Catalog.LinkAsync(file.Id, "Deal", "7", null, null, Token);

        var rules = new SeeingRules(FileVisibility.Of(["Contract"], unclassified: true));
        var limited = CatalogWith(rules);
        async Task<List<string?>> Listed(FileCatalog catalog, string? storage, int pageSize)
        {
            List<string?> names = [];
            string? cursor = null;
            do
            {
                var page = await catalog.ListAsync(storage, null, false, cursor, pageSize, Token);
                Assert.True(page.Items.Count <= pageSize);
                names.AddRange(page.Items.Select(i => i.File?.FileName));
                cursor = page.Cursor;
            }
            while (cursor != null);
            return names;
        }

        // Left out of lists (in the query, so every page is full), gets, links and events, as if it weren't there.
        Assert.Equal(["a-contract.pdf", "c-loose.txt"], await Listed(limited, null, 500));
        Assert.Equal(["a-contract.pdf", "c-loose.txt"], await Listed(limited, null, 1));
        Assert.Null(await limited.GetFileAsync(invoice.Id, Token));
        Assert.NotNull(await limited.GetFileAsync(contract.Id, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => limited.OpenAsync(invoice.Id, null, null, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => limited.SetTagsAsync(invoice.Id, ["Seen"], null, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => limited.LinkAsync(invoice.Id, "Deal", "8", null, null, Token));
        Assert.Equal([contract.Id], (await limited.LinksOfRecordAsync("Deal", "7", Token)).Select(l => l.FileId));
        Assert.Empty(await limited.LinksOfFileAsync(invoice.Id, Token));
        Assert.Empty(await limited.EventsAsync(invoice.Id, Token));
        // Other storages, as the rules say: everything in Share.
        Assert.Equal(["d-shared.pdf"], await Listed(limited, Share, 500));
        // Without Unclassified.
        var typedOnly = CatalogWith(new SeeingRules(FileVisibility.Of(["Contract", "Invoice"], unclassified: false)));
        Assert.Equal(["a-contract.pdf", "b-invoice.pdf"], await Listed(typedOnly, null, 500));
        Assert.Null(await typedOnly.GetFileAsync(loose.Id, Token));
        // Rules together see what each sees.
        var both = CatalogWith(FileRules.All(rules, new SeeingRules(FileVisibility.Of(["Contract", "Invoice"], unclassified: false))));
        Assert.Equal(["a-contract.pdf"], await Listed(both, null, 500));

        // Each change says the type the file has once it's made, and a classification the type it had.
        await limited.UploadAsync(new FileUpload { FileName = "e-new.pdf", Content = new MemoryStream(Content(5)), FileType = " Invoice " }, Token);
        await limited.SetFileTypeAsync(contract.Id, "Invoice", null, Token);
        await limited.SetFileTypeAsync(loose.Id, "Contract", null, Token);
        await limited.SetFileTypeAsync(loose.Id, null, null, Token);
        await limited.SetTagsAsync(loose.Id, ["Kept"], null, Token);
        Assert.Equal(
            [(FileAction.Upload, "Invoice", null), (FileAction.ChangeDetails, "Invoice", "Contract"), (FileAction.ChangeDetails, "Contract", null),
             (FileAction.ChangeDetails, null, "Contract"), (FileAction.ChangeDetails, null, null)],
            rules.Changes.Select(c => (c.Action, c.FileType, c.FormerType)));
        // Once it's an Invoice, this caller no longer sees it.
        Assert.Null(await limited.GetFileAsync(contract.Id, Token));
    }

    [Fact]
    public async Task Copy_KeepsTheTypeTagsAndMetadata_ButNotTheLinks_AnywhereItGoes()
    {
        var rules = new SeeingRules(FileVisibility.All);
        var catalog = CatalogWith(rules);
        var file = await Upload(Content(300, 21), "contract.pdf");
        await catalog.SetFileTypeAsync(file.Id, "Contract", null, Token);
        await catalog.SetTagsAsync(file.Id, ["signed"], null, Token);
        await catalog.SetMetadataAsync(file.Id, new Dictionary<string, string?> { ["owner"] = "ada", [FileCatalog.SourcePrefix + "author"] = "scanner" }, null, Token);
        await catalog.LinkAsync(file.Id, "Project", "7", null, null, Token);
        var copies = await catalog.CreateFolderAsync(Share, null, "Copies", null, Token);
        rules.Changes.Clear();

        // To another storage, into a folder.
        var copy = await catalog.CopyAsync(file.Id, Share, copies.Id, null, "user-2", Token);
        Assert.NotEqual(file.Id, copy.Id);
        Assert.Equal((Share, "Contract", copies.Id), (copy.Storage, copy.FileType, copy.ParentFolderId));
        Assert.Equal(["signed"], copy.Tags);
        Assert.Equal("ada", copy.Metadata["owner"]);
        Assert.DoesNotContain(FileCatalog.SourcePrefix + "author", copy.Metadata.Keys);
        Assert.Empty(await catalog.LinksOfFileAsync(copy.Id, Token));
        Assert.Equal(Content(300, 21), Memory.ContentAt("/Copies/contract.pdf"));
        Assert.Equal(Content(300, 21), await Read(copy.Id));
        Assert.Equal(Content(300, 21), await Read(file.Id));
        Assert.StartsWith("sha256:", copy.Hash);
        Assert.Contains(await catalog.EventsAsync(copy.Id, Token), e => e.Action == FileEventActions.Copied && e.Detail!.StartsWith("from contract.pdf in the Database"));
        Assert.Contains(await catalog.EventsAsync(file.Id, Token), e => e.Action == FileEventActions.Copied && e.Detail!.StartsWith("to Copies/contract.pdf in Share"));
        // The rules are asked about the copy: from the Database, to Share's folder.
        Assert.Contains(rules.Changes, c => c.Action == FileAction.Copy && c.Storage == "" && c.To == Share && c.Folder?.Id == copies.Id && c.FileType == "Contract");

        // Inside a storage, with a new name: by the storage itself (Share copies), or streamed (the Database).
        var again = await catalog.CopyAsync(copy.Id, Share, null, "contract-2.pdf", null, Token);
        Assert.Equal(Content(300, 21), Memory.ContentAt("/contract-2.pdf"));
        var inDatabase = await catalog.CopyAsync(file.Id, null, null, "contract-3.pdf", null, Token);
        Assert.Equal(Content(300, 21), await Read(inDatabase.Id));
        Assert.Null(inDatabase.Storage);
        Assert.NotEqual(again.Id, inDatabase.Id);
    }

    [Fact]
    public async Task Transfer_KeepsTheIdLinksAndDetails_AndRemovesTheOriginal()
    {
        var file = await Upload(Content(400, 22), "minutes.txt");
        await Catalog.LinkAsync(file.Id, "Meeting", "3", null, null, Token);
        await Catalog.SetTagsAsync(file.Id, ["board"], null, Token);
        var archive = await Catalog.CreateFolderAsync(Share, null, "Archive", null, Token);
        var inDatabase = file.ExternalId!;

        // The Database to Share: the same file, now there; the Database's content is gone.
        var moved = await Catalog.TransferAsync(file.Id, Share, archive.Id, "user-2", Token);
        Assert.Equal((file.Id, Share, archive.Id, "/Archive/minutes.txt"), (moved.Id, moved.Storage, moved.ParentFolderId, moved.Path));
        Assert.Equal(["board"], moved.Tags);
        Assert.Single(await Catalog.LinksOfFileAsync(file.Id, Token));
        Assert.Equal(Content(400, 22), Memory.ContentAt("/Archive/minutes.txt"));
        Assert.Equal(Content(400, 22), await Read(file.Id));
        Assert.Null(await new DatabaseStorageProvider(Host.OpenFileStore).GetAsync(inDatabase, Token));
        Assert.Contains(await Catalog.EventsAsync(file.Id, Token), e => e.Action == FileEventActions.Moved && e.Detail == "the Database → Archive/minutes.txt in Share");
        Assert.Equal([file.Id], (await ListAll(Share, archive.Id)).Select(i => i.File!.Id));
        Assert.DoesNotContain(await ListAll(null, null), i => i.File?.Id == file.Id);

        // Share to the Disk, then back to the Database.
        await Catalog.TransferAsync(file.Id, Disk, null, null, Token);
        Assert.Null(Memory.ContentAt("/Archive/minutes.txt"));
        Assert.Equal(Content(400, 22), await File.ReadAllBytesAsync(Path.Combine(DiskRoot, "minutes.txt"), Token));
        var back = await Catalog.TransferAsync(file.Id, null, null, null, Token);
        Assert.Equal(((string?)null, (string?)null), (back.Storage, back.Path));
        Assert.False(File.Exists(Path.Combine(DiskRoot, "minutes.txt")));
        Assert.Equal(Content(400, 22), await Read(file.Id));
        // Into its own storage it's a move; a deleted file must be restored first.
        var folder = await Catalog.CreateFolderAsync(null, null, "Kept", null, Token);
        Assert.Equal(folder.Id, (await Catalog.TransferAsync(file.Id, null, folder.Id, null, Token)).ParentFolderId);
        await Catalog.DeleteAsync(file.Id, null, Token);
        await Assert.ThrowsAsync<FileRuleException>(() => Catalog.TransferAsync(file.Id, Share, null, null, Token));
    }

    [Fact]
    public async Task Transfer_WhoseOriginalCantBeDeleted_IsRetried_ThenLeftBehind()
    {
        var catalog = CatalogWith(null, cleanupDelays: [TimeSpan.Zero, TimeSpan.Zero]);
        var stuck = await catalog.UploadAsync(new FileUpload { FileName = "stuck.bin", Content = new MemoryStream(Content(50, 23)), Storage = Share }, Token);
        var freed = await catalog.UploadAsync(new FileUpload { FileName = "freed.bin", Content = new MemoryStream(Content(60, 24)), Storage = Share }, Token);
        Memory.FailDeletes = "The share is offline.";

        // The moves stand; the originals are still there, to be tried again.
        await catalog.TransferAsync(stuck.Id, Disk, null, null, Token);
        await catalog.TransferAsync(freed.Id, Disk, null, null, Token);
        Assert.Equal(Disk, (await catalog.GetFileAsync(stuck.Id, Token))!.Storage);
        Assert.Equal(Content(50, 23), Memory.ContentAt("/stuck.bin"));
        Assert.Equal(Content(50, 23), await File.ReadAllBytesAsync(Path.Combine(DiskRoot, "stuck.bin"), Token));

        // A catalog without the share (one that runs elsewhere) leaves them alone: not tried, not counted.
        var elsewhere = new FileCatalog(Host.OpenFileStore) { CleanupDelays = [TimeSpan.Zero, TimeSpan.Zero] };
        Assert.Equal(2, await elsewhere.CleanupsDueAsync(Token));
        for (var i = 0; i < 3; i++)
            Assert.Equal(0, await elsewhere.CleanUpAsync(Token));
        Assert.Equal(2, await catalog.CleanupsDueAsync(Token));

        // A retry that fails; then the share is back, and the next one deletes both.
        Assert.Equal(0, await catalog.CleanUpAsync(Token));
        Assert.DoesNotContain(await catalog.EventsAsync(stuck.Id, Token), e => e.Action == FileEventActions.LeftBehind);
        Memory.FailDeletes = null;
        Assert.Equal(2, await catalog.CleanUpAsync(Token));
        Assert.Null(Memory.ContentAt("/freed.bin"));
        Assert.Null(Memory.ContentAt("/stuck.bin"));

        // One whose every try fails: after the last, it's left behind.
        var third = await catalog.UploadAsync(new FileUpload { FileName = "third.bin", Content = new MemoryStream(Content(70, 25)), Storage = Share }, Token);
        Memory.FailDeletes = "Locked.";
        await catalog.TransferAsync(third.Id, Disk, null, null, Token);
        Assert.Equal(0, await catalog.CleanUpAsync(Token));
        Assert.Equal(0, await catalog.CleanUpAsync(Token));
        Assert.Contains(await catalog.EventsAsync(third.Id, Token), e => e.Action == FileEventActions.LeftBehind && e.Detail!.Contains("after 3 tries: Locked."));
        // Given up: not tried again.
        Memory.FailDeletes = null;
        Assert.Equal(0, await catalog.CleanUpAsync(Token));
        Assert.Equal(Content(70, 25), Memory.ContentAt("/third.bin"));
        Assert.DoesNotContain(await catalog.EventsAsync(freed.Id, Token), e => e.Action == FileEventActions.LeftBehind);
    }

    [Fact]
    public async Task Transfer_OutOfAReadOnlyStorage_LeavesTheOriginal_AndIntoOneIsRefused()
    {
        var file = await Catalog.UploadAsync(new FileUpload { FileName = "kept.bin", Content = new MemoryStream(Content(80, 26)), Storage = Share }, Token);
        var local = await Upload(Content(90, 27), "local.bin");
        var readOnly = CatalogWith(FileRules.ReadOnly(Share), readOnlyShare: true);

        var moved = await readOnly.TransferAsync(file.Id, Disk, null, null, Token);
        Assert.Equal(Disk, moved.Storage);
        Assert.Equal(Content(80, 26), Memory.ContentAt("/kept.bin"));
        Assert.Contains(await readOnly.EventsAsync(file.Id, Token), e => e.Action == FileEventActions.LeftBehind && e.Detail!.Contains("Share is read-only"));
        Assert.Equal(0, await readOnly.CleanUpAsync(Token));
        // Nothing goes into it, by a copy or a move.
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.CopyAsync(local.Id, Share, null, null, null, Token));
        await Assert.ThrowsAsync<FileRuleException>(() => readOnly.TransferAsync(local.Id, Share, null, null, Token));
        Assert.False(readOnly.Allows(new FileChange(FileAction.Copy, "", local, null, null) { To = Share }));
        Assert.True(readOnly.Allows(new FileChange(FileAction.Copy, Share, moved, null, null) { To = Disk }));
    }

    [Fact]
    public async Task ContentThatChanged_IsntCopiedOrMoved_AndFailsItsCheck()
    {
        var file = await Catalog.UploadAsync(new FileUpload { FileName = "ledger.bin", Content = new MemoryStream(Content(120, 28)), Storage = Disk }, Token);
        // Changed outside the catalog, the same length: only the hash tells.
        await File.WriteAllBytesAsync(Path.Combine(DiskRoot, "ledger.bin"), Content(120, 29), Token);

        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.CopyAsync(file.Id, Share, null, null, null, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.TransferAsync(file.Id, Share, null, null, Token));
        Assert.Null(Memory.ContentAt("/ledger.bin"));
        Assert.Equal(Disk, (await Catalog.GetFileAsync(file.Id, Token))!.Storage);

        var failed = await Catalog.VerifyAsync(file.Id, "checker", Token);
        Assert.False(failed.Matches);
        Assert.NotEqual(failed.Expected, failed.Actual);
        Assert.Contains(await Catalog.EventsAsync(file.Id, Token), e => e.Action == FileEventActions.VerifyFailed && e.By == "checker");

        // A file that's as it was passes, in the Database and in a storage.
        foreach (var storage in new string?[] { null, Share })
        {
            var good = await Catalog.UploadAsync(new FileUpload { FileName = "good.bin", Content = new MemoryStream(Content(130, 30)), Storage = storage }, Token);
            var verified = await Catalog.VerifyAsync(good.Id, null, Token);
            Assert.True(verified.Matches, storage);
            Assert.Equal(130, verified.Length);
            Assert.Contains(await Catalog.EventsAsync(good.Id, Token), e => e.Action == FileEventActions.Verified);
        }
    }

    /// <summary>Rules that see what they're given in the Database, and everything elsewhere, and keep the changes they're asked about.</summary>
    private sealed class SeeingRules(FileVisibility seen) : IFileRules
    {
        public List<FileChange> Changes { get; } = [];

        public void Check(FileChange change) => Changes.Add(change);

        public FileVisibility Visible(string storage) => storage.Length == 0 ? seen : FileVisibility.All;
    }

    [Fact]
    public async Task Upload_OfTheWrongLength_KeepsNothing()
    {
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.UploadAsync(
            new FileUpload { FileName = "short.bin", Content = new MemoryStream(Content(10)), Length = 11 }, Token));

        Assert.Empty(await ListAll(null, null, includeDeleted: true));
        Assert.Empty((await new DatabaseStorageProvider(Host.OpenFileStore).ListAsync(null, null, 10, Token)).Entries);
    }

    [Fact]
    public async Task ReplaceContent_KeepsTheFile_AndDropsTheOldContent()
    {
        var file = await Upload(Content(400_000, 8), "v1.bin");
        var shared = await Upload(Content(100, 9), "v1.bin", Share);

        var replaced = await Catalog.ReplaceContentAsync(file.Id, new MemoryStream(Content(50_000, 10)), "user-4", Token);
        var replacedShared = await Catalog.ReplaceContentAsync(shared.Id, new MemoryStream(Content(60, 11)), "user-4", Token);

        Assert.Equal(file.Id, replaced.Id);
        Assert.Equal(50_000, replaced.Size);
        Assert.NotEqual(file.StorageId, replaced.StorageId);
        Assert.Null(await new DatabaseStorageProvider(Host.OpenFileStore).GetAsync(file.StorageId.ToString(), Token));
        Assert.Equal(Content(50_000, 10), await Read(file.Id));
        Assert.Equal("/v1.bin", replacedShared.ExternalId);
        Assert.NotEqual(shared.ETag, replacedShared.ETag);
        Assert.Equal(Content(60, 11), Memory.ContentAt("/v1.bin"));
    }

    [Fact]
    public async Task UpdateTables_AddsWhatAnOlderStoreLacks()
    {
        Assert.SkipWhen(Host.FileStoreBuilder is null, "No file store builder.");
        var old = Host.Provider.Upload(FileRecord.FromStream(new MemoryStream(Content(30, 12)), "old.bin"));
        using (var store = Host.OpenFileStore())
        {
            // A store made before the catalog: only relational stores have columns and tables to take away.
            Assert.SkipUnless(store is Microsoft.EntityFrameworkCore.DbContext db && Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.IsRelational(db.Database),
                "Only relational stores have columns to drop.");
            var context = (Microsoft.EntityFrameworkCore.DbContext)store;
            var sql = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(context);
            string Table(Type type)
            {
                var entity = context.Model.FindEntityType(type)!;
                return sql.DelimitIdentifier(Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetTableName(entity)!,
                    Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(entity));
            }
            void Run(string command) => Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRaw(context.Database, command);
            foreach (var column in new[] { nameof(FileRecord.Storage), nameof(FileRecord.ExternalId), nameof(FileRecord.Path), nameof(FileRecord.LastSeenAt),
                         nameof(FileRecord.ETag), nameof(FileRecord.Hash), nameof(FileRecord.ExternalModifiedAt), nameof(FileRecord.FileType) })
                Run($"ALTER TABLE {Table(typeof(FileRecord))} DROP COLUMN {sql.DelimitIdentifier(column)}");
            foreach (var column in new[] { nameof(FolderRecord.Storage), nameof(FolderRecord.ExternalId), nameof(FolderRecord.Path), nameof(FolderRecord.LastSeenAt) })
                Run($"ALTER TABLE {Table(typeof(FolderRecord))} DROP COLUMN {sql.DelimitIdentifier(column)}");
            Run($"ALTER TABLE {Table(typeof(StorageItem))} DROP COLUMN {sql.DelimitIdentifier(nameof(StorageItem.Pending))}");
            Run($"DROP TABLE {Table(typeof(FileLink))}");
            Run($"DROP TABLE {Table(typeof(FileEvent))}");
            Run($"DROP TABLE {Table(typeof(UploadSession))}");
            Run($"DROP TABLE {Table(typeof(StorageScan))}");
            Run($"DROP TABLE {Table(typeof(StorageCleanup))}");
        }

        var result = Host.FileStoreBuilder!.UpdateTables();

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(Content(30, 12), await Read(old.Id));
        await Catalog.LinkAsync(old.Id, "Project", "1", null, null, Token);
        Assert.Single(await Catalog.LinksOfFileAsync(old.Id, Token));
        Assert.Equal(StorageStatus.Attached, (await Catalog.GetFileAsync(old.Id, Token))!.Status);
        var session = await Catalog.StartUploadAsync(new UploadStart { FileName = "after.bin", Length = 3 }, Token);
        await Catalog.SendPartAsync(session.Id, 0, new MemoryStream([1, 2, 3]), Token);
        Assert.Equal([1, 2, 3], await Read((await Catalog.FinishUploadAsync(session.Id, Token)).Id));
        await Catalog.ScanAsync(Disk, null, Token);
        Assert.NotNull(await Catalog.ScanStateAsync(Disk, Token));
        Assert.Equal(0, await Catalog.CleanUpAsync(Token));
    }

    public static TheoryData<string?> PartStorages => new() { null, Disk };

    [Theory]
    [MemberData(nameof(PartStorages))]
    public async Task UploadInParts_ResumesAndMakesTheFile(string? storage)
    {
        var content = Content(FileStorageSettings.DefaultChunkSize * 2 + 777, 20);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
        var folder = await Catalog.CreateFolderAsync(storage, null, "Incoming", null, Token);
        var session = await Catalog.StartUploadAsync(new UploadStart
        {
            Storage = storage, FolderId = folder.Id, FileName = "big.zip", Length = content.Length, Sha256 = sha,
            Tags = ["Intake"], Metadata = new Dictionary<string, string> { ["Source"] = "Scanner" }, FileType = "Archive", By = "user-5"
        }, Token);
        Assert.Equal(0, session.Received);
        Assert.Equal("application/zip", session.MimeType);

        session = await Catalog.SendPartAsync(session.Id, 0, new MemoryStream(content, 0, 100_000), Token);
        // After a break: ask where to carry on, and send from a little before it.
        var resumed = (await Catalog.GetUploadAsync(session.Id, Token))!;
        Assert.Equal(100_000, resumed.Received);
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.FinishUploadAsync(session.Id, Token));
        session = await Catalog.SendPartAsync(session.Id, 90_000, new MemoryStream(content, 90_000, 300_000), Token);
        var from = (int)session.Received;
        session = await Catalog.SendPartAsync(session.Id, from, new MemoryStream(content, from, content.Length - from), Token);
        Assert.Equal(content.Length, session.Received);
        Assert.Empty(await ListAll(storage, folder.Id));

        var file = await Catalog.FinishUploadAsync(session.Id, Token);

        Assert.Equal("big.zip", file.FileName);
        Assert.Equal(folder.Id, file.ParentFolderId);
        Assert.Equal(content.Length, file.Size);
        Assert.Equal("sha256:" + sha.ToLowerInvariant(), file.Hash);
        Assert.Equal(["Intake"], file.Tags);
        Assert.Equal("Scanner", file.Metadata["Source"]);
        Assert.Equal("Archive", file.FileType);
        Assert.Equal("user-5", file.UploadedBy);
        Assert.Equal(content, await Read(file.Id));
        Assert.Null(await Catalog.GetUploadAsync(session.Id, Token));
        Assert.Equal([file.Id], (await ListAll(storage, folder.Id)).Select(i => i.Id));
        if (storage == Disk)
            Assert.Equal(content, File.ReadAllBytes(Path.Combine(DiskRoot, "Incoming", "big.zip")));
    }

    [Theory]
    [MemberData(nameof(PartStorages))]
    public async Task UploadInParts_WithTheWrongHash_KeepsNothing(string? storage)
    {
        var session = await Catalog.StartUploadAsync(new UploadStart { Storage = storage, FileName = "bad.bin", Length = 1000, Sha256 = new string('a', 64) }, Token);
        await Catalog.SendPartAsync(session.Id, 0, new MemoryStream(Content(1000, 21)), Token);

        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.FinishUploadAsync(session.Id, Token));

        Assert.Null(await Catalog.GetUploadAsync(session.Id, Token));
        Assert.Empty(await ListAll(storage, null));
        Assert.Empty((await new DatabaseStorageProvider(Host.OpenFileStore).ListAsync(null, null, 10, Token)).Entries);
        if (storage == Disk)
            Assert.Empty(Directory.GetFiles(DiskRoot));
    }

    [Fact]
    public async Task UploadInParts_RefusesGaps_AndMoreThanTheLength()
    {
        var session = await Catalog.StartUploadAsync(new UploadStart { FileName = "exact.bin", Length = 100 }, Token);

        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.SendPartAsync(session.Id, 10, new MemoryStream(Content(10)), Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.SendPartAsync(session.Id, 0, new MemoryStream(Content(101)), Token));

        // Too much arrived, so it was given up.
        Assert.Null(await Catalog.GetUploadAsync(session.Id, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.SendPartAsync(session.Id, 0, new MemoryStream(Content(10)), Token));
    }

    [Fact]
    public async Task UploadSessions_Expire_AndCancel()
    {
        var expiring = CatalogWith(null, TimeSpan.Zero);
        var stale = await expiring.StartUploadAsync(new UploadStart { FileName = "stale.bin", Length = 10, Storage = Disk }, Token);
        var other = await expiring.StartUploadAsync(new UploadStart { FileName = "other.bin", Length = 10 }, Token);

        await Assert.ThrowsAsync<FileStorageException>(() => expiring.SendPartAsync(stale.Id, 0, new MemoryStream(Content(10)), Token));
        Assert.Equal(1, await expiring.ExpireUploadsAsync(Token));
        Assert.Null(await Catalog.GetUploadAsync(other.Id, Token));
        Assert.Empty(Directory.GetFiles(DiskRoot));

        var cancelled = await Catalog.StartUploadAsync(new UploadStart { FileName = "never.bin", Length = 10 }, Token);
        await Catalog.SendPartAsync(cancelled.Id, 0, new MemoryStream(Content(5)), Token);
        await Catalog.CancelUploadAsync(cancelled.Id, Token);
        await Catalog.CancelUploadAsync(cancelled.Id, Token);
        Assert.Null(await Catalog.GetUploadAsync(cancelled.Id, Token));
        Assert.Equal(0, await Catalog.ExpireUploadsAsync(Token));
    }

    [Fact]
    public async Task UploadInParts_NeedsAStorageThatTakesThem_AndFollowsTheRules()
    {
        await Assert.ThrowsAsync<StorageNotSupportedException>(() => Catalog.StartUploadAsync(new UploadStart { FileName = "x.bin", Length = 1, Storage = Share }, Token));
        await Assert.ThrowsAsync<FileRuleException>(() => CatalogWith(FileRules.ReadOnly(Disk)).StartUploadAsync(new UploadStart { FileName = "x.bin", Length = 1, Storage = Disk }, Token));
    }

    /// <summary>Writes a file into <see cref="DiskRoot"/> as another program would, making its folders.</summary>
    private string PutOnDisk(string path, byte[] content)
    {
        var full = Path.Combine(DiskRoot, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        return full;
    }

    /// <summary>Scans a storage and records every file change it found.</summary>
    private async Task<(ScanResult Scan, List<FileRecord?> Recorded)> ScanAndRecord(string storage, ScanOptions? options = null, IFileCatalog? catalog = null)
    {
        catalog ??= Catalog;
        var scan = await catalog.ScanAsync(storage, options, Token);
        List<FileRecord?> recorded = [];
        foreach (var change in scan.Files)
            recorded.Add(await catalog.RecordAsync(storage, change, null, "scan", Token));
        return (scan, recorded);
    }

    [Fact]
    public async Task Scan_FindsWhatWasMadeOutside_FoldersFirst()
    {
        _ = DiskStorage;
        PutOnDisk("Invoices/2026/march.pdf", Content(400, 30));
        PutOnDisk("readme.txt", Content(50, 31));
        var uploaded = await Upload(Content(70, 32), "uploaded.bin", Disk);

        var (scan, recorded) = await ScanAndRecord(Disk, new ScanOptions { By = "scan" });

        // Folders are recorded by the scan; the files it hands on, the uploaded one aside (the catalog has it).
        Assert.Equal(2, scan.FoldersAdded);
        Assert.Equal(2, scan.Added);
        Assert.Equal(5, scan.Seen);
        var invoices = (await ListAll(Disk, null)).Single(i => i.Name == "Invoices").Folder!;
        var year = (await ListAll(Disk, invoices.Id)).Single().Folder!;
        Assert.Equal("/Invoices/2026", year.Path);
        var march = (await ListAll(Disk, year.Id)).Single().File!;
        Assert.Equal("march.pdf", march.FileName);
        Assert.Equal("application/pdf", march.MimeType);
        Assert.Equal(400, march.Size);
        Assert.Equal("scan", march.UploadedBy);
        Assert.Equal([FileEventActions.Found], await Actions(march.Id));
        Assert.Equal(Content(400, 30), await Read(march.Id));
        Assert.Equal([FileEventActions.Found], await Actions(year.Id));
        Assert.Equal(["readme.txt", "uploaded.bin"], (await ListAll(Disk, null)).Where(i => i.File != null).Select(i => i.Name).Order());
        Assert.DoesNotContain(recorded, r => r!.Id == uploaded.Id);

        // Nothing has changed since, so a second scan finds nothing.
        var again = await Catalog.ScanAsync(Disk, null, Token);
        Assert.Empty(again.Files);
        Assert.Equal(0, again.FoldersAdded);
        var state = (await Catalog.ScanStateAsync(Disk, Token))!;
        Assert.NotNull(state.FinishedAt);
        Assert.Equal(5, state.Seen);
        Assert.Equal(0, state.Added);
        Assert.Null(state.Error);
        Assert.Null(await Catalog.ScanStateAsync(Share, Token));
    }

    /// <summary>Everything under /Invoices in Disk is an Invoice (Gears' folder rules, S6b step 6).</summary>
    private sealed class InvoiceFolder : IFileTypeRules
    {
        public List<string> Asked { get; } = [];

        public string? TypeFor(string storage, string path)
        {
            Asked.Add($"{storage}:{path}");
            return storage == Disk && path.StartsWith("/Invoices/", StringComparison.OrdinalIgnoreCase) ? "Invoice" : null;
        }
    }

    [Fact]
    public async Task TypeRules_TypeWhatArrivesWithoutOne_AndTheRulesCheckIt()
    {
        _ = DiskStorage;
        var seen = new SeeingRules(FileVisibility.All);
        var typer = new InvoiceFolder();
        var catalog = CatalogWith(seen, typeRules: typer);
        var invoices = await catalog.CreateFolderAsync(Disk, null, "Invoices", null, Token);

        // Uploads: into the folder, typed; elsewhere, Unclassified; a type given is kept.
        var march = await catalog.UploadAsync(new FileUpload { FileName = "march.pdf", Content = new MemoryStream(Content(10)), Storage = Disk, FolderId = invoices.Id }, Token);
        var loose = await catalog.UploadAsync(new FileUpload { FileName = "loose.pdf", Content = new MemoryStream(Content(10)), Storage = Disk }, Token);
        var given = await catalog.UploadAsync(new FileUpload { FileName = "given.pdf", Content = new MemoryStream(Content(10)), Storage = Disk, FolderId = invoices.Id, FileType = "Receipt" }, Token);
        Assert.Equal(("Invoice", null, "Receipt"), (march.FileType, loose.FileType, given.FileType));
        Assert.Contains($"{Disk}:/Invoices/march.pdf", typer.Asked);
        // The rules see the type it's getting.
        Assert.Equal("Invoice", seen.Changes.First(c => c.Action == FileAction.Upload).FileType);

        // In parts, likewise.
        var session = await catalog.StartUploadAsync(new UploadStart { FileName = "april.pdf", Length = 5, Storage = Disk, FolderId = invoices.Id }, Token);
        await catalog.SendPartAsync(session.Id, 0, new MemoryStream(Content(5)), Token);
        Assert.Equal("Invoice", (await catalog.FinishUploadAsync(session.Id, Token)).FileType);

        // Scanned: a new file found under /Invoices is typed.
        PutOnDisk("Invoices/2026/may.pdf", Content(20, 40));
        var (_, recorded) = await ScanAndRecord(Disk, null, catalog);
        Assert.Equal("Invoice", recorded.Single(r => r!.FileName == "may.pdf")!.FileType);
    }

    /// <summary>A request body as ASP.NET gives it: it can't seek, and refuses to be read synchronously.</summary>
    private sealed class AsyncOnlyStream(byte[] content) : Stream
    {
        private readonly MemoryStream _inner = new(content);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous operations are disallowed.");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => _inner.ReadAsync(buffer, offset, count, token);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => _inner.ReadAsync(buffer, token);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Upload_ReadsARequestsBody_Asynchronously()
    {
        Assert.SkipUnless(Host.HasFileStore, $"{Host.ProviderName} has no file store.");
        var content = Content(200_000, 65);
        var file = await Catalog.UploadAsync(new FileUpload { FileName = "streamed.bin", Content = new AsyncOnlyStream(content) }, Token);
        Assert.Equal(content.Length, file.Size);
        Assert.Equal(content, await Read(file.Id));
    }

    [Fact]
    public async Task FileTypeRecords_AreInsertedUnderTheirFilesKeys_AndUpdated()
    {
        Assert.SkipUnless(Host.HasFileStore, $"{Host.ProviderName} has no file store.");
        var file = await Upload(Content(10, 63), "lease.pdf");

        // A file type's record takes its file's key: a key doesn't mean it exists yet.
        var made = Host.Provider.Insert(new Contract { Id = file.Id, Counterparty = "Acme", Value = 1250.5m });
        Assert.Equal(file.Id, made.Id);
        Assert.Equal("Acme", Host.Provider.Fetch<Contract>(file.Id).Counterparty);

        var changed = Host.Provider.Fetch<Contract>(file.Id);
        changed.Counterparty = "Acme Ltd";
        Host.Provider.Update(changed);
        Assert.Equal(("Acme Ltd", 1250.5m), (Host.Provider.Fetch<Contract>(file.Id).Counterparty, Host.Provider.Fetch<Contract>(file.Id).Value));

        var other = await Upload(Content(10, 64), "deed.pdf");
        Host.Provider.Upsert(new Contract { Id = other.Id, Counterparty = "Bold" });
        Assert.Equal("Bold", Host.Provider.Fetch<Contract>(other.Id).Counterparty);
        Host.Provider.Delete<Contract>(file.Id);
        Assert.Single(Host.Provider.Find<Contract>(q => q.ToList()));
    }

    [Fact]
    public async Task FileProperties_LinkTheirFiles_AsRecordsAreSaved_ChangedAndDeleted()
    {
        Assert.SkipUnless(Host.HasFileStore, $"{Host.ProviderName} has no file store.");
        var scan = await Upload(Content(10, 60), "scan.pdf");
        var photo = await Upload(Content(10, 61), "photo.jpg");
        var other = await Upload(Content(10, 62), "other.pdf");
        async Task<List<(string, string, string?)>> Links(FileRecord file)
            => [.. (await Catalog.LinksOfFileAsync(file.Id, Token)).Select(l => (l.RecordType, l.RecordKey, l.Property)).OrderBy(l => l.Item2).ThenBy(l => l.Item3)];
        async Task<StorageStatus> Status(FileRecord file) => (await Catalog.GetFileAsync(file.Id, Token))!.Status;

        // A new record links what its File properties name: as JSON with the id, or the id alone.
        var claim = Host.Provider.Insert(new Claim { Title = "Hail", Scan = $"{{\"id\":\"{scan.Id}\",\"name\":\"scan.pdf\"}}", Photo = photo.Id.ToString() });
        var key = claim.Id.ToString();
        Assert.Equal([("Claim", key, "Scan")], await Links(scan));
        Assert.Equal([("Claim", key, "Photo")], await Links(photo));
        Assert.True((await Status(scan)).HasFlag(StorageStatus.Attached));
        Assert.Contains(FileEventActions.Linked, await Actions(scan.Id));
        // The record's key is kept as a Key too, for queries to join on; one that isn't a Key isn't.
        Assert.Equal(claim.Id, Assert.Single(await Catalog.LinksOfFileAsync(scan.Id, Token)).RecordId);
        var plain = await Catalog.LinkAsync(photo.Id, "Shelf", "S-1", null, null, Token);
        Assert.Null(plain.RecordId);
        await Catalog.UnlinkAsync(photo.Id, "Shelf", "S-1", null, null, Token);

        // Changed: the file it names now is linked, the one it no longer names unlinked (and Orphaned).
        var fetched = Host.Provider.Fetch<Claim>(claim.Id);
        fetched.Scan = other.Id.ToString();
        fetched.Photo = null;
        Host.Provider.Update(fetched);
        Assert.Empty(await Links(scan));
        Assert.True((await Status(scan)).HasFlag(StorageStatus.Orphaned));
        Assert.False((await Status(scan)).HasFlag(StorageStatus.Attached));
        Assert.Empty(await Links(photo));
        Assert.Equal([("Claim", key, "Scan")], await Links(other));

        // A fetched record is a detached copy (as an API's update is): it's compared with what's stored, not with itself.
        var copy = Host.Provider.Fetch<Claim>(claim.Id);
        copy.Scan = scan.Id.ToString();
        Host.Provider.Update(copy);
        Assert.Equal([("Claim", key, "Scan")], await Links(scan));
        Assert.Empty(await Links(other));

        // Several at once, and one file named by two records.
        var batch = Host.Provider.Insert(new[] { new Claim { Title = "One", Photo = photo.Id.ToString() }, new Claim { Title = "Two", Photo = photo.Id.ToString() } }).ToList();
        Assert.Equal(2, (await Links(photo)).Count);
        Host.Provider.Delete<Claim>(batch[0].Id);
        Assert.Equal([("Claim", batch[1].Id.ToString(), "Photo")], await Links(photo));
        Assert.True((await Status(photo)).HasFlag(StorageStatus.Attached));

        // Deleted: all of its links go. A value naming no file in the catalog is saved, and links nothing.
        Host.Provider.Delete(Host.Provider.Fetch<Claim>(claim.Id));
        Assert.Empty(await Links(scan));
        var odd = Host.Provider.Insert(new Claim { Title = "Odd", Scan = "not a file", Photo = new Key().ToString() });
        Assert.Equal("not a file", Host.Provider.Fetch<Claim>(odd.Id).Scan);
        var last = Host.Provider.Fetch<Claim>(batch[1].Id);
        last.Photo = "{}";
        Host.Provider.Update(last);
        Assert.Empty(await Links(photo));
        Assert.True((await Status(photo)).HasFlag(StorageStatus.Orphaned));
    }

    [Fact]
    public async Task Outbox_HoldsAFilesArrivalsChangesAndMissing_UntilTheyreRaised()
    {
        _ = DiskStorage;
        var uploaded = await Upload(Content(20, 50), "report.pdf", Disk);
        await Catalog.ReplaceContentAsync(uploaded.Id, new MemoryStream(Content(30, 51)), "user-2", Token);
        await Catalog.RenameAsync(uploaded.Id, "final.pdf", "user-2", Token);
        PutOnDisk("Inbox/scan.tif", Content(10, 52));
        var (_, found) = await ScanAndRecord(Disk);
        var scanned = found.Single()!;

        var pending = await Catalog.PendingEventsAsync(token: Token);

        // A file's arrivals and content changes, oldest first; not the rename, nor the folder the scan found.
        Assert.Equal([(uploaded.Id, FileEventActions.Uploaded), (uploaded.Id, FileEventActions.Replaced), (scanned.Id, FileEventActions.Found)],
            pending.Select(p => (p.Event.FileId, p.Event.Action)));
        Assert.Equal("final.pdf", pending[0].File!.FileName);
        Assert.Equal(2, (await Catalog.PendingEventsAsync(2, Token)).Count);

        await Catalog.MarkRaisedAsync([.. pending.Take(2).Select(p => p.Event.Id)], Token);
        Assert.Equal(scanned.Id, Assert.Single(await Catalog.PendingEventsAsync(token: Token)).Event.FileId);
        await Catalog.MarkRaisedAsync([.. pending.Select(p => p.Event.Id)], Token);
        Assert.Empty(await Catalog.PendingEventsAsync(token: Token));

        // Gone from the storage: Missing waits too, and a purged file's events come without it.
        File.Delete(Path.Combine(DiskRoot, "Inbox", "scan.tif"));
        await ScanAndRecord(Disk);
        var missing = Assert.Single(await Catalog.PendingEventsAsync(token: Token));
        Assert.Equal(FileEventActions.Missing, missing.Event.Action);
        await Catalog.MarkRaisedAsync([missing.Event.Id], Token);
        var brief = await Upload(Content(5, 53), "brief.txt");
        await Catalog.DeleteAsync(brief.Id, null, Token);
        await Catalog.PurgeAsync(brief.Id, null, Token);
        var purged = Assert.Single(await Catalog.PendingEventsAsync(token: Token));
        Assert.Equal(brief.Id, purged.Event.FileId);
        Assert.Null(purged.File);
    }

    [Fact]
    public async Task Scan_Preview_FindsWhatAScanWould_AndRecordsNothing()
    {
        _ = DiskStorage;
        PutOnDisk("Invoices/2026/march.pdf", Content(400, 46));
        PutOnDisk("readme.txt", Content(50, 47));

        var preview = await Catalog.ScanAsync(Disk, new ScanOptions { Preview = true }, Token);

        Assert.Equal(2, preview.FoldersAdded);
        Assert.Equal(2, preview.Added);
        Assert.Equal(4, preview.Seen);
        Assert.Empty(await ListAll(Disk, null));
        Assert.Null(await Catalog.ScanStateAsync(Disk, Token));

        // A real scan finds the same; then a preview of a removal marks nothing Missing.
        var (scan, _) = await ScanAndRecord(Disk);
        Assert.Equal(preview.Added, scan.Added);
        Assert.Equal(preview.FoldersAdded, scan.FoldersAdded);
        Directory.Delete(Path.Combine(DiskRoot, "Invoices"), recursive: true);
        var gone = await Catalog.ScanAsync(Disk, new ScanOptions { Preview = true }, Token);
        Assert.Equal(1, gone.Removed);
        Assert.Equal(2, gone.FoldersRemoved);
        Assert.DoesNotContain(await ListAll(Disk, null), i => i.Folder?.Status.HasFlag(StorageStatus.Missing) == true);
        Assert.Equal(2, (await Catalog.ScanStateAsync(Disk, Token))!.Added);
    }

    [Fact]
    public async Task Scan_FindsChanges_MarksWhatsGoneMissing_AndBringsItBack()
    {
        _ = DiskStorage;
        var keep = PutOnDisk("Shared/keep.docx", Content(100, 33));
        var gone = PutOnDisk("Shared/gone.csv", Content(100, 34));
        PutOnDisk("Old/notes.txt", Content(10, 35));
        await ScanAndRecord(Disk);
        var shared = (await ListAll(Disk, null)).Single(i => i.Name == "Shared").Folder!;
        var files = (await ListAll(Disk, shared.Id)).ToDictionary(i => i.Name, i => i.File!);
        await Catalog.SetMetadataAsync(files["keep.docx"].Id, new Dictionary<string, string?> { ["Owner"] = "Finance" }, "user-1", Token);

        File.WriteAllBytes(keep, Content(150, 36));
        File.SetLastWriteTimeUtc(keep, DateTime.UtcNow.AddMinutes(5));
        File.Delete(gone);
        Directory.Delete(Path.Combine(DiskRoot, "Old"), recursive: true);
        var (scan, recorded) = await ScanAndRecord(Disk);

        Assert.Equal(1, scan.Changed);
        Assert.Equal(2, scan.Removed);
        Assert.Equal(1, scan.FoldersRemoved);
        var changed = (await Catalog.GetFileAsync(files["keep.docx"].Id, Token))!;
        Assert.Equal(150, changed.Size);
        Assert.Equal("Finance", changed.Metadata["Owner"]);
        Assert.Equal(Content(150, 36), await Read(changed.Id));
        Assert.Contains(FileEventActions.Modified, await Actions(changed.Id));
        var missing = (await Catalog.GetFileAsync(files["gone.csv"].Id, Token))!;
        Assert.True(missing.Status.HasFlag(StorageStatus.Missing));
        Assert.Equal(FileEventActions.Missing, (await Actions(missing.Id)).Last());
        await Assert.ThrowsAsync<FileMissingException>(() => Read(missing.Id));
        var old = (await ListAll(Disk, null)).Single(i => i.Name == "Old").Folder!;
        Assert.True(old.Status.HasFlag(StorageStatus.Missing));
        // Recording a change again (a retried step) changes nothing more.
        foreach (var change in scan.Files)
            await Catalog.RecordAsync(Disk, change, null, "scan", Token);
        Assert.Single((await Actions(missing.Id)).Where(a => a == FileEventActions.Missing));
        Assert.Single((await Actions(changed.Id)).Where(a => a == FileEventActions.Modified));
        // A scan doesn't hand on what's already Missing.
        Assert.Empty((await Catalog.ScanAsync(Disk, null, Token)).Files);

        File.WriteAllBytes(gone, Content(100, 34));
        var (back, _) = await ScanAndRecord(Disk);

        Assert.Equal(1, back.Added);
        var returned = (await Catalog.GetFileAsync(missing.Id, Token))!;
        Assert.False(returned.Status.HasFlag(StorageStatus.Missing));
        Assert.Equal(FileEventActions.Returned, (await Actions(returned.Id)).Last());
        Assert.Equal(Content(100, 34), await Read(returned.Id));
        Assert.Equal(2, (await ListAll(Disk, shared.Id)).Count);
    }

    [Fact]
    public async Task Scan_KeepsTheStoragesProperties_AsSourceMetadata_AndWhatWasRead()
    {
        _ = DiskStorage;
        var hidden = PutOnDisk("secret.txt", Content(10, 37));
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        var scan = await Catalog.ScanAsync(Disk, null, Token);
        var change = Assert.Single(scan.Files);

        var file = (await Catalog.RecordAsync(Disk, change, new ScanDetails
        {
            Source = new Dictionary<string, string> { ["exif.Model"] = "X100", ["source.pdf.Pages"] = "3" },
            MimeType = "text/x-secret"
        }, "scan", Token))!;

        Assert.Equal("text/x-secret", file.MimeType);
        if (OperatingSystem.IsWindows())
            Assert.Equal("true", file.Metadata["source.hidden"]);
        Assert.Equal("X100", file.Metadata["source.exif.Model"]);
        Assert.Equal("3", file.Metadata["source.pdf.Pages"]);

        // The next scan's details replace the source metadata; people's metadata stays.
        await Catalog.SetMetadataAsync(file.Id, new Dictionary<string, string?> { ["Owner"] = "Legal" }, "user-1", Token);
        File.SetAttributes(hidden, FileAttributes.Normal);
        File.WriteAllBytes(hidden, Content(20, 38));
        var changed = Assert.Single((await Catalog.ScanAsync(Disk, null, Token)).Files);
        file = (await Catalog.RecordAsync(Disk, changed, null, "scan", Token))!;
        Assert.DoesNotContain(file.Metadata.Keys, k => k.StartsWith(FileCatalog.SourcePrefix + "exif", StringComparison.Ordinal));
        Assert.False(file.Metadata.ContainsKey("source.hidden"));
        Assert.Equal("Legal", file.Metadata["Owner"]);
    }

    [Fact]
    public async Task Scan_LeavesOutWhatTheFilterDoes_ButNotWhatsGone()
    {
        _ = DiskStorage;
        PutOnDisk("~temp/a.txt", Content(5, 39));
        PutOnDisk("keep.txt", Content(5, 40));
        PutOnDisk("skip.tmp", Content(5, 41));
        var uploaded = await Upload(Content(5, 42), "upload.tmp", Disk);
        var filter = new ScanOptions { Include = e => !e.Name.StartsWith('~') && !e.Name.EndsWith(".tmp", StringComparison.Ordinal) };

        var (scan, _) = await ScanAndRecord(Disk, filter);

        Assert.Equal(0, scan.FoldersAdded);
        Assert.Equal(["keep.txt"], scan.Files.Select(f => f.Entry!.Name));
        // A file the catalog has is Missing once it's gone, whatever the filter.
        File.Delete(Path.Combine(DiskRoot, "upload.tmp"));
        var (after, _) = await ScanAndRecord(Disk, filter);
        Assert.Equal(1, after.Removed);
        Assert.True((await Catalog.GetFileAsync(uploaded.Id, Token))!.Status.HasFlag(StorageStatus.Missing));
    }

    [Fact]
    public async Task Scan_OfOneFolder_LeavesTheRestAlone()
    {
        _ = DiskStorage;
        PutOnDisk("A/one.txt", Content(5, 43));
        PutOnDisk("B/two.txt", Content(5, 44));
        await ScanAndRecord(Disk);
        File.Delete(Path.Combine(DiskRoot, "B", "two.txt"));
        PutOnDisk("A/three.txt", Content(5, 45));
        var a = (await ListAll(Disk, null)).Single(i => i.Name == "A").Folder!;

        var (scan, _) = await ScanAndRecord(Disk, new ScanOptions { Folder = a.ExternalId });

        Assert.Equal(["three.txt"], scan.Files.Select(f => f.Entry!.Name));
        var b = (await ListAll(Disk, null)).Single(i => i.Name == "B").Folder!;
        Assert.False((await ListAll(Disk, b.Id)).Single().File!.Status.HasFlag(StorageStatus.Missing));
        await Assert.ThrowsAsync<FileStorageException>(() => Catalog.ScanAsync(Disk, new ScanOptions { Folder = "/Nowhere" }, Token));
    }

    [Fact]
    public async Task Scan_ThatFailsPartWay_MarksNothingMissing_AndKeepsWhy()
    {
        var flaky = new FailingStorage(Memory);
        var catalog = new FileCatalog(Host.OpenFileStore, [new CatalogStorage("Flaky", flaky)]);
        await Memory.CreateFolderAsync(null, "Docs", Token);
        await Memory.WriteAsync("/Docs", "a.txt", new MemoryStream(Content(5, 46)), null, Token);
        await Memory.WriteAsync(null, "b.txt", new MemoryStream(Content(5, 47)), null, Token);
        await ScanAndRecord("Flaky", null, catalog);

        flaky.FailIn = "/Docs";
        await Assert.ThrowsAsync<FileStorageException>(() => catalog.ScanAsync("Flaky", null, Token));

        var docs = (await catalog.ListAsync("Flaky", null, false, null, 100, Token)).Items.Single(i => i.Name == "Docs").Folder!;
        var a = (await catalog.ListAsync("Flaky", docs.Id, false, null, 100, Token)).Items.Single().File!;
        Assert.False(a.Status.HasFlag(StorageStatus.Missing));
        var state = (await catalog.ScanStateAsync("Flaky", Token))!;
        Assert.Null(state.FinishedAt);
        Assert.NotNull(state.LastFinishedAt);
        Assert.Contains("can't be read", state.Error);
    }

    [Fact]
    public async Task Scan_IsntForTheDatabase()
    {
        await Assert.ThrowsAsync<StorageNotSupportedException>(() => Catalog.ScanAsync("", null, Token));
        await Assert.ThrowsAsync<StorageNotSupportedException>(() => Catalog.RecordAsync("", new StorageChange(StorageChangeKind.Removed, "x", null), null, null, Token));
    }

    /// <summary>A storage that can't list one folder, as a share that drops off part way through a walk.</summary>
    private sealed class FailingStorage(IStorageProvider inner) : IStorageProvider
    {
        public string? FailIn { get; set; }
        public string Kind => inner.Kind;
        public StorageCapabilities Capabilities => inner.Capabilities;

        public Task<StoragePage> ListAsync(string? folder = null, string? cursor = null, int pageSize = IStorageProvider.DefaultPageSize, CancellationToken token = default)
            => folder != null && folder == FailIn ? throw new FileStorageException($"{folder} can't be read.") : inner.ListAsync(folder, cursor, pageSize, token);
        public Task<StorageEntry?> GetAsync(string id, CancellationToken token = default) => inner.GetAsync(id, token);
        public Task<Stream> OpenReadAsync(StorageEntry entry, ByteRange? range = null, CancellationToken token = default) => inner.OpenReadAsync(entry, range, token);
        public Task<StorageEntry> WriteAsync(string? folder, string name, Stream content, StorageWriteOptions? options = null, CancellationToken token = default)
            => inner.WriteAsync(folder, name, content, options, token);
        public Task<StorageEntry> CreateFolderAsync(string? folder, string name, CancellationToken token = default) => inner.CreateFolderAsync(folder, name, token);
        public Task DeleteAsync(StorageEntry entry, CancellationToken token = default) => inner.DeleteAsync(entry, token);
        public Task<StorageEntry> MoveAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default) => inner.MoveAsync(entry, folder, name, token);
        public Task<StorageEntry> CopyAsync(StorageEntry entry, string? folder, string? name = null, CancellationToken token = default) => inner.CopyAsync(entry, folder, name, token);
        public Task<StorageChangeSet> ChangesAsync(string? since, CancellationToken token = default) => inner.ChangesAsync(since, token);
    }
}
