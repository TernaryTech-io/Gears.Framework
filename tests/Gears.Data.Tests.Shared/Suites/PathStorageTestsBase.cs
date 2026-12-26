namespace Gears.Data.Tests;

/// <summary>
/// A folder as a storage (<see cref="PathStorageProvider"/>): the storage contract, plus nothing
/// reaching outside the root, names both Windows and Linux take, working files kept out of
/// sight, case, links, and walking for changes (<see cref="StorageChanges"/>). It runs in a temp
/// folder; set <c>TERNARY_UNC</c> to a writable UNC folder to run it there too
/// (<see cref="UncPathStorageTestsBase"/>).
/// </summary>
public abstract class PathStorageTestsBase : StorageProviderTestsBase
{
    private PathStorageProvider? _storage;

    /// <summary>The folder the storage is over, made for the test and removed after it.</summary>
    protected string Root { get; }

    protected PathStorageTestsBase()
    {
        Root = Path.Combine(BaseFolder(), "gears-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    /// <summary>Where the test's folder is made: the temp folder.</summary>
    protected virtual string BaseFolder() => Path.GetTempPath();

    /// <summary>The storage, as itself.</summary>
    protected PathStorageProvider Disk => _storage ??= new PathStorageProvider(Root);

    /// <inheritdoc/>
    protected override IStorageProvider Storage => Disk;

    /// <inheritdoc/>
    protected override string UnknownId => "/nothing-here.bin";

    [Theory]
    [InlineData("/../outside.txt")]
    [InlineData("/a/../../outside.txt")]
    [InlineData("/./a.txt")]
    [InlineData("relative.txt")]
    [InlineData("/a\\b.txt")]
    [InlineData("/C:/Windows")]
    [InlineData("/a//b.txt")]
    public async Task Ids_ThatReachOutsideOrArentPaths_AreRefused(string id)
    {
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Root)!, "outside.txt"), "outside");

        Assert.Null(await Storage.GetAsync(id, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.OpenReadAsync(new StorageEntry { Id = id, Path = id, Name = "x" }, null, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.WriteAsync(id, "x.txt", new MemoryStream([1]), null, Token));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("LPT1")]
    [InlineData("a:b.txt")]
    [InlineData("what?.txt")]
    [InlineData("pipe|name")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    [InlineData("..")]
    [InlineData("tab\tname")]
    [InlineData(".~0123456789abcdef0123456789abcdef.gears-upload")]
    public async Task Names_WindowsOrLinuxRefuse_AreRefused(string name)
    {
        Assert.False(PathStorageProvider.ValidName(name));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.WriteAsync(null, name, new MemoryStream([1]), null, Token));
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.CreateFolderAsync(null, name, Token));
    }

    [Theory]
    [InlineData("report (final).pdf")]
    [InlineData("été 2026.docx")]
    [InlineData(".hidden")]
    [InlineData("CONSOLE.txt")]
    public void Names_BothTake_AreValid(string name) => Assert.True(PathStorageProvider.ValidName(name));

    [Fact]
    public async Task Writes_LeaveNoWorkingFiles_AndUploadsAreNotListed()
    {
        await Write(Content(1000), "done.bin");
        var upload = await Disk.StartUploadAsync(null, "coming.bin", null, Token);
        await Disk.SendPartAsync(upload.Id, 0, new MemoryStream(Content(100)), Token);

        Assert.Equal(["done.bin"], (await ListAll()).Select(e => e.Name));
        Assert.Single(Directory.GetFiles(Root, "*" + PathStorageProvider.WorkingSuffix));

        await Disk.AbortUploadAsync(upload.Id, Token);
        Assert.Empty(Directory.GetFiles(Root, "*" + PathStorageProvider.WorkingSuffix));
    }

    [Fact]
    public async Task Ids_ArePathsFromTheRoot()
    {
        var folder = await Storage.CreateFolderAsync(null, "Invoices", Token);
        var file = await Storage.WriteAsync(folder.Id, "march.pdf", new MemoryStream(Content(10)), null, Token);

        Assert.Equal("/Invoices", folder.Id);
        Assert.Equal("/Invoices/march.pdf", file.Id);
        Assert.Equal(file.Id, file.Path);
        Assert.True(File.Exists(Path.Combine(Root, "Invoices", "march.pdf")));
        Assert.StartsWith("a-", file.ETag);
        Assert.Equal(StorageHash.Sha256, file.Hash!.Algorithm);
    }

    [Fact]
    public async Task FilesWrittenOutside_AreSeen_AndAReadOnlyOneSaysSo()
    {
        var path = Path.Combine(Root, "dropped.txt");
        File.WriteAllText(path, "dropped in by someone");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var entry = (await ListAll()).Single();

        Assert.Equal("dropped.txt", entry.Name);
        Assert.Equal("true", entry.Properties[PathStorageProvider.ReadOnlyProperty]);
        Assert.Equal("dropped in by someone"u8.ToArray(), await Read(entry));
        await Storage.DeleteAsync(entry, Token);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CaseOnly_IsOneName_WhereTheFileSystemIgnoresCase()
    {
        var lower = await Write(Content(10, 1), "notes.txt");

        if (Disk.IgnoresCaseInNames)
            await Assert.ThrowsAsync<FileStorageException>(() => Write(Content(10, 2), "NOTES.txt"));
        else
        {
            await Write(Content(10, 2), "NOTES.txt");
            Assert.Equal(2, (await ListAll()).Count);
        }

        var renamed = await Storage.MoveAsync(lower, null, "Notes.txt", Token);
        Assert.Equal("/Notes.txt", renamed.Id);
        Assert.Contains(await ListAll(), e => e.Name == "Notes.txt");
        Assert.Equal(Content(10, 1), await Read(renamed));
    }

    [Fact]
    public async Task Links_AreLeftOut_AndRefused()
    {
        var outside = Path.Combine(Path.GetDirectoryName(Root)!, "gears-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "secret");
        try
        {
            var link = Path.Combine(Root, "link");
            try
            {
                Directory.CreateSymbolicLink(link, outside);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Windows needs a privilege for symbolic links, but not for a junction.
                if (!OperatingSystem.IsWindows() || !MakeJunction(link, outside))
                    Assert.Skip($"Can't make a symbolic link or junction here: {ex.Message}");
            }

            Assert.DoesNotContain(await ListAll(), e => e.Name == "link");
            Assert.Null(await Storage.GetAsync("/link/secret.txt", Token));
            await Assert.ThrowsAsync<FileStorageException>(() => Storage.ListAsync("/link", null, 10, Token));

            var following = new PathStorageProvider(Root, new PathStorageOptions { FollowLinks = true });
            Assert.NotNull(await following.GetAsync("/link/secret.txt", Token));
        }
        finally
        {
            // The link itself first (deleting it doesn't touch its target), then what it pointed at.
            var made = Path.Combine(Root, "link");
            if (Directory.Exists(made))
                Directory.Delete(made);
            Directory.Delete(outside, recursive: true);
        }
    }

    /// <summary>Makes a directory junction with <c>mklink /J</c> (Windows; no privilege needed).</summary>
    private static bool MakeJunction(string link, string target)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;
        process.WaitForExit(10_000);
        return process.ExitCode == 0 && Directory.Exists(link);
    }

    [Fact]
    public void TheRoot_MustBeThere_UnlessItsToBeMade()
    {
        var missing = Path.Combine(Root, "not-yet");

        Assert.Throws<FileStorageException>(() => new PathStorageProvider(missing));
        var made = new PathStorageProvider(missing, new PathStorageOptions { CreateRoot = true });

        Assert.True(Directory.Exists(missing));
        Assert.Equal(missing, made.Root);
    }

    [Fact]
    public async Task TheRoot_CantBeDeleted()
    {
        await Assert.ThrowsAsync<FileStorageException>(() => Storage.DeleteAsync(new StorageEntry { Id = "/", Path = "/", Name = "" }, Token));
        Assert.True(Directory.Exists(Root));
    }

    [Fact]
    public async Task Walk_GoesThroughEverything_AndCompareFindsTheChanges()
    {
        var docs = await Storage.CreateFolderAsync(null, "Docs", Token);
        var kept = await Storage.WriteAsync(docs.Id, "kept.txt", new MemoryStream(Content(10, 1)), null, Token);
        var changed = await Storage.WriteAsync(docs.Id, "changed.txt", new MemoryStream(Content(10, 2)), null, Token);
        var gone = await Write(Content(10, 3), "gone.txt");
        List<StorageEntry> before = [];
        await foreach (var entry in StorageChanges.WalkAsync(Storage, token: Token))
            before.Add(entry);
        var known = before.Select(e => new KnownEntry(e.Id, e.ETag, e.Size, e.ModifiedAt)).ToList();

        await Storage.WriteAsync(docs.Id, "changed.txt", new MemoryStream(Content(20, 4)), new StorageWriteOptions { Overwrite = true }, Token);
        await Storage.DeleteAsync(gone, Token);
        var added = await Storage.WriteAsync(null, "new.txt", new MemoryStream(Content(10, 5)), null, Token);
        List<StorageEntry> after = [];
        await foreach (var entry in StorageChanges.WalkAsync(Storage, token: Token))
            after.Add(entry);

        Assert.Equal(["/Docs", "/gone.txt", "/Docs/changed.txt", "/Docs/kept.txt"], before.Select(e => e.Id));
        var changes = StorageChanges.Compare(after, known, Disk.IgnoresCaseInNames);
        Assert.Equal(3, changes.Count);
        Assert.Contains(changes, c => c.Kind == StorageChangeKind.Added && c.Id == added.Id);
        Assert.Contains(changes, c => c.Kind == StorageChangeKind.Changed && c.Id == changed.Id);
        Assert.Contains(changes, c => c.Kind == StorageChangeKind.Removed && c.Id == gone.Id && c.Entry == null);
        Assert.DoesNotContain(changes, c => c.Id == kept.Id);
    }

    [Fact]
    public void Compare_UsesTheETag_WhereBothHaveOne_ElseSizeAndTime()
    {
        var at = new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc);
        StorageEntry Entry(string id, string? etag, long size, DateTime modified) => new() { Id = id, Path = id, Name = id, Size = size, ModifiedAt = modified, ETag = etag };

        var changes = StorageChanges.Compare(
            [Entry("/same-etag", "e1", 99, at.AddHours(1)), Entry("/new-etag", "e2", 10, at), Entry("/no-etag", null, 10, at.AddMilliseconds(400)), Entry("/bigger", null, 11, at), Entry("/CASE", "c", 1, at)],
            [new KnownEntry("/same-etag", "e1", 10, at), new KnownEntry("/new-etag", "e1", 10, at), new KnownEntry("/no-etag", null, 10, at), new KnownEntry("/bigger", null, 10, at), new KnownEntry("/case", "c", 1, at)],
            ignoreCase: true);

        Assert.Equal(["/new-etag", "/bigger"], changes.Select(c => c.Id));
        Assert.All(changes, c => Assert.Equal(StorageChangeKind.Changed, c.Kind));
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        base.Dispose();
    }
}

/// <summary>The Path storage suite on a UNC share (<c>TERNARY_UNC</c>, a writable folder); skipped without it.</summary>
public abstract class UncPathStorageTestsBase : PathStorageTestsBase
{
    /// <inheritdoc/>
    protected override string BaseFolder()
    {
        var unc = Environment.GetEnvironmentVariable("TERNARY_UNC");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(unc), "TERNARY_UNC isn't set to a writable UNC folder.");
        return unc!;
    }
}
