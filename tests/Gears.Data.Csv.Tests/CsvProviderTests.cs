using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace Gears.Data.Csv.Tests;

/// <summary>
/// The CSV provider end to end through dependency injection: loading and converting columns by
/// header and position, in-memory CRUD, saving a file that loads back, and its options.
/// </summary>
public sealed class CsvProviderTests : IDisposable
{
    private const string Header = "Name,Price,Qty,Category,Released,Active,Margin,Notes";
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "gears-data-tests", "csv");
    private readonly List<ServiceProvider> _containers = [];
    private readonly List<string> _files = [];

    public CsvProviderTests()
    {
        Directory.CreateDirectory(Folder);
        // The default conversion provider parses with the current culture.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    private string WriteCsv(params string[] lines)
    {
        var path = Path.Combine(Folder, $"{Guid.NewGuid():N}.csv");
        File.WriteAllLines(path, lines);
        _files.Add(path);
        return path;
    }

    private (ProductCsvProvider Provider, TestLog Log) Open(string path, string extra = "", Action<DatabaseSettings>? configure = null)
    {
        var log = new TestLog();
        var settings = new DatabaseSettings().UseConnection($"Filename={path}{extra}").UseExistingDatabase();
        configure?.Invoke(settings);
        var services = new ServiceCollection();
        services.AddLogging(b => b.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(log));
        services.UseCsvDataSource<CsvProduct>(settings);
        var container = services.BuildServiceProvider();
        _containers.Add(container);
        return (container.GetRequiredService<ProductCsvProvider>(), log);
    }

    private string SampleFile()
        => WriteCsv(Header,
            "Widget,9.99,3,Hardware,2026-01-15,true,25%,first",
            "Gadget,120.50,0,software,2025-12-01,false,7.5%,");

    [Fact]
    public void Load_ConvertsColumnsByHeaderAndPosition()
    {
        var (provider, _) = Open(SampleFile());

        var products = provider.Find<CsvProduct>(q => q.OrderBy(p => p.Name).ToList()).ToList();
        Assert.Equal(2, products.Count);
        var widget = products[1];
        Assert.Equal("Widget", widget.Name);
        Assert.Equal(9.99m, widget.Price);
        Assert.Equal(3, widget.Quantity);
        Assert.Equal(Category.Hardware, widget.Category);
        Assert.Equal(new DateTime(2026, 1, 15), widget.Released);
        Assert.True(widget.Active);
        Assert.Equal(25d, widget.Margin);
        Assert.Equal("first", widget.Notes);
        Assert.Equal(Category.Software, products[0].Category);
        Assert.Null(products[0].Notes);
        Assert.All(products, p => Assert.False(p.Id.IsNull));
    }

    [Fact]
    public void Crud_WorksInMemory()
    {
        var (provider, _) = Open(SampleFile());

        var added = provider.Insert(new CsvProduct { Name = "Doohickey", Price = 1m, Quantity = 9 });
        Assert.Equal(9, provider.Fetch<CsvProduct>(added.Id).Quantity);

        added.Quantity = 10;
        provider.Update(added);
        Assert.Equal(10, provider.Fetch<CsvProduct>(added.Id).Quantity);

        provider.Delete<CsvProduct>(added.Id);
        Assert.Throws<RecordNotFoundException>(() => provider.Fetch<CsvProduct>(added.Id));
        Assert.Equal(2, provider.Find<CsvProduct>(q => q.ToList()).Count());
    }

    [Fact]
    public void SaveNewFile_WritesAFileThatLoadsBack()
    {
        var (provider, _) = Open(SampleFile());
        provider.Insert(new CsvProduct { Name = "Saved", Price = 3.25m, Quantity = 4, Category = Category.Software, Released = new DateTime(2026, 2, 3), Margin = 12 });
        var copy = Path.Combine(Folder, $"{Guid.NewGuid():N}.csv");
        _files.Add(copy);

        provider.Execute(db => db.SaveNewFile(copy));

        var (reloaded, _) = Open(copy);
        var saved = Assert.Single(reloaded.Find<CsvProduct>(q => q.Where(p => p.Name == "Saved").ToList()));
        Assert.Equal(3.25m, saved.Price);
        Assert.Equal(4, saved.Quantity);
        Assert.Equal(Category.Software, saved.Category);
        Assert.Equal(new DateTime(2026, 2, 3), saved.Released);
        Assert.Equal(3, reloaded.Find<CsvProduct>(q => q.ToList()).Count());
    }

    [Fact]
    public void ReadOnly_RefusesWrites()
    {
        var (provider, _) = Open(SampleFile(), ";ReadOnly=true");

        Assert.Throws<ReadOnlyDataSourceException>(() => provider.Insert(new CsvProduct { Name = "Nope" }));
        Assert.Equal(2, provider.Find<CsvProduct>(q => q.ToList()).Count());
    }

    [Fact]
    public void UnconvertibleValue_ThrowsWithRowAndColumn()
    {
        var (provider, _) = Open(WriteCsv(Header, "Widget,9.99,lots,Hardware,2026-01-15,true,25%,"));

        var ex = Assert.ThrowsAny<TernaryDataException>(() => provider.Find<CsvProduct>(q => q.ToList()));
        Assert.Contains("Qty", ex.Message);
        Assert.Contains("lots", ex.Message);
    }

    [Fact]
    public void CsvOptions_ComeFromAdditionalProperties()
    {
        var path = WriteCsv("Name;Price;Qty;Category;Released;Active;Margin;Notes", "Semi;1.5;2;Hardware;2026-01-01;true;1%;x");

        var (provider, _) = Open(path, configure: s => s.AdditionalProperties["Separator"] = ";");

        var product = Assert.Single(provider.Find<CsvProduct>(q => q.ToList()));
        Assert.Equal("Semi", product.Name);
        Assert.Equal(1.5m, product.Price);
    }

    public void Dispose()
    {
        foreach (var container in _containers)
            container.Dispose();
        foreach (var file in _files)
            File.Delete(file);
    }
}
