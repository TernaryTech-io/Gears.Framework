using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>Runs performance tests one at a time so they don't skew each other's timings.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PerformanceCollection
{
    public const string Name = "Performance";
}

/// <summary>
/// Timings for file storage and CRUD, written to the test output and appended to
/// <see cref="PerfRecorder.ResultsPath"/>. Excluded from normal runs with
/// <c>--filter "Category!=Performance"</c>; run alone with <c>--filter "Category=Performance"</c>.
/// </summary>
[Trait("Category", "Performance")]
[Collection(PerformanceCollection.Name)]
public abstract class PerformanceTestsBase : ProviderSuite
{
    private const int MiB = 1024 * 1024;

    /// <summary>Information, as a production app would log; Trace capture would skew the timings.</summary>
    protected override LogLevel MinimumLogLevel => LogLevel.Information;

    public static TheoryData<int, int> FileSizesAndChunkSizes()
    {
        var data = new TheoryData<int, int>();
        foreach (var size in new[] { 1 * MiB, 3_500_000, 10 * MiB, 50 * MiB })
            foreach (var chunk in new[] { 64 * 1024, FileStorageSettings.DefaultChunkSize, 1 * MiB })
                data.Add(size, chunk);
        // The original POC used tiny chunks; 1 KiB (the minimum) shows what that costs.
        data.Add(3_500_000, FileStorageSettings.MinChunkSize);
        return data;
    }

    [Theory]
    [MemberData(nameof(FileSizesAndChunkSizes))]
    public void FileUploadAndDownload(int size, int chunkSize)
    {
        Assert.SkipUnless(Host.HasFileStore, "The provider has no file store.");
        var host = NewHost(s => s.FileStorage.ChunkSize = chunkSize);
        var content = new byte[size];
        new Random(size).NextBytes(content);

        // Warm up the model and connection so the timing measures the transfer.
        host.Provider.Upload(FileRecord.FromStream(new MemoryStream([1]), "warmup.bin"));

        FileRecord record = null!;
        PerfRecorder.Measure(host.ProviderName, "file.upload", () =>
            record = host.Provider.Upload(FileRecord.FromStream(new MemoryStream(content), "perf.bin")), size, chunkSize);
        FileRecord downloaded = null!;
        PerfRecorder.Measure(host.ProviderName, "file.download", () =>
            downloaded = host.Provider.Download(record.Id), size, chunkSize);

        Assert.Equal(size, downloaded.Stream!.Length);
    }

    [Fact]
    public void FileUpload_3_5MB_IsFast()
    {
        Assert.SkipUnless(Host.HasFileStore, "The provider has no file store.");
        // Regression guard for the original POC, which took minutes for this file.
        var content = new byte[3_500_000];
        new Random(35).NextBytes(content);
        Host.Provider.Upload(FileRecord.FromStream(new MemoryStream([1]), "warmup.bin"));

        var elapsed = PerfRecorder.Measure(Host.ProviderName, "file.upload.guard",
            () => Host.Provider.Upload(FileRecord.FromStream(new MemoryStream(content), "guard.bin")),
            content.Length, Host.Settings.FileStorage.ChunkSize);

        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"Uploading 3.5 MB took {elapsed.TotalMilliseconds:F0} ms.");
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void BulkInsert_OneCall(int count)
    {
        var notes = Enumerable.Range(1, count).Select(i => new Note { Sequence = i, Text = $"note {i}" }).ToList();
        Host.Provider.Insert(new Note { Sequence = 0 });

        PerfRecorder.Measure(Host.ProviderName, "insert.bulk", () => Host.Provider.Insert(notes), count: count);

        Assert.Equal(count + 1, Host.Provider.Find<Note>(q => q.ToList()).Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(1_000)]
    public void BulkInsert_ByMaxBatchSize(int maxBatchSize)
    {
        const int count = 10_000;
        var host = NewHost(s => s.MaxBatchSize = maxBatchSize);
        var notes = Enumerable.Range(1, count).Select(i => new Note { Sequence = i, Text = $"note {i}" }).ToList();
        host.Provider.Insert(new Note { Sequence = 0 });

        PerfRecorder.Measure(host.ProviderName, $"insert.bulk.batch{maxBatchSize}", () => host.Provider.Insert(notes), count: count);
    }

    [Fact]
    public void Insert_OneCallPerRecord()
    {
        const int count = 500;
        Host.Provider.Insert(new Note { Sequence = 0 });

        PerfRecorder.Measure(Host.ProviderName, "insert.single", () =>
        {
            for (int i = 1; i <= count; i++)
                Host.Provider.Insert(new Note { Sequence = i });
        }, count: count);
    }

    [Fact]
    public void Query_10k_Rows()
    {
        const int count = 10_000;
        Host.Provider.Insert(Enumerable.Range(1, count).Select(i => new Note { Sequence = i, Text = $"note {i}" }).ToList());

        List<Note> loaded = null!;
        PerfRecorder.Measure(Host.ProviderName, "query.all", () =>
            loaded = Host.Provider.Find<Note>(q => q.AsNoTracking().ToList()).ToList(), count: count);
        PerfRecorder.Measure(Host.ProviderName, "query.indexed", () =>
        {
            for (int i = 1; i <= 200; i++)
                Host.Provider.Find<Note>(q => q.FirstOrDefault(n => n.Sequence == i * 50));
        }, count: 200);

        Assert.Equal(count, loaded.Count);
    }

    [Fact]
    public void GraphInsert_CustomersOrdersLines()
    {
        Assert.SkipUnless(Host.SupportsNavigations, "The provider doesn't store navigations between records.");
        const int customers = 100;
        var graph = Enumerable.Range(1, customers).Select(c => new Customer
        {
            Name = $"Customer {c}",
            Email = $"c{c}@example.com",
            Orders = Enumerable.Range(1, 5).Select(o => new Order
            {
                Total = o * 10m,
                Lines = Enumerable.Range(1, 3).Select(l => new OrderLine { Sku = $"S{l}", Quantity = l, UnitPrice = 1m }).ToList()
            }).ToList()
        }).ToList();
        Host.Provider.Insert(new Note { Sequence = 0 });

        PerfRecorder.Measure(Host.ProviderName, "insert.graph", () => Host.Provider.Insert(graph), count: customers * (1 + 5 + 15));

        List<Customer> loaded = null!;
        PerfRecorder.Measure(Host.ProviderName, "query.graph", () =>
            loaded = Host.Provider.Find<Customer>(q => Host.WithOrdersAndLines(q).ToList()).ToList(),
            count: customers * (1 + 5 + 15));

        Assert.Equal(customers * 15, loaded.Sum(c => c.Orders.Sum(o => o.Lines.Count)));
    }
}
