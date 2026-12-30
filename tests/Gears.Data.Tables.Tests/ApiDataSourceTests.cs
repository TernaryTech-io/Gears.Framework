using Gears.Data.Query;
using Microsoft.Extensions.DependencyInjection;

namespace Gears.Data.Tables.Tests;

public class ApiDataSourceTests : IDisposable
{
    private readonly MemorySheets _sheets = new()
    {
        Sheets =
        {
            ["Orders"] =
            [
                ["Order ID", "Customer", "Total", "Placed", "Paid"],
                ["A-1", "Acme", 12.5m, new DateTime(2026, 1, 2), true],
                ["A-2", "Globex", "n/a", null, false],
                [null, " ", null, null, null],
                ["A-3", "Initech", 40m, new DateTime(2026, 3, 4), null]
            ],
            ["Notes"] = [["Text"], ["one"], ["two"], ["three"]]
        }
    };

    private readonly ServiceProvider _services;

    public ApiDataSourceTests()
    {
        _services = new ServiceCollection().AddLogging().AddSingleton<ITableClientFactory>(_sheets)
            .UseApiDataSource<ISales>(Settings()).UseApiDataSource<IArchive>(Settings()).BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private static DatabaseSettings Settings() => new DatabaseSettings { Mode = DataSourceMode.ExistingDatabase, Migrations = { Enabled = false } }.UseConnection("the sheet");

    private SalesProvider Sales => _services.GetRequiredService<SalesProvider>();

    [Fact]
    public void Find_ReadsRowsAsRecords()
    {
        var orders = Sales.Find<Order>(q => q.ToList()).ToList();

        Assert.Equal("the sheet", _sheets.Opened);
        Assert.Equal(["A-1", "A-2", "A-3"], orders.Select(o => o.OrderId));
        Assert.Equal(new DateOnly(2026, 1, 2), orders[0].Placed);
        Assert.True(orders[0].Paid);
        // Text in a number's column, and an empty yes/no: no value, not a failure.
        Assert.Null(orders[1].Total);
        Assert.False(orders[2].Paid);
    }

    [Fact]
    public void Queries_RunAsTheQueryBuilderWritesThem()
    {
        var source = Api.Query.RecordQuerySchema.For(typeof(Order));
        var query = new QueryModel { Source = "Order", Sort = [new QuerySort("Total", true)], Take = 1 };

        Assert.Equal("A-3", Assert.Single(Sales.Find<Order>(q => LinqTranslator.Apply(q, query, source).ToList())).OrderId);
    }

    [Fact]
    public void Update_WritesOnlyTheCellsThatChanged()
    {
        var order = Sales.Fetch<Order>(Key.Of("A-2"));
        order.Customer = "Globex Corp";
        Sales.Update(order);

        // Not Total: what it holds isn't a number, but nobody changed it.
        Assert.Equal(["Orders!3.Customer"], _sheets.Written);
        Assert.Equal("n/a", _sheets.Sheets["Orders"][2][2]);
        Assert.Equal("Globex Corp", Sales.Fetch<Order>(Key.Of("A-2")).Customer);
    }

    [Fact]
    public void Update_WithoutChanges_WritesNothing()
    {
        Sales.Update(Sales.Fetch<Order>(Key.Of("A-1")));
        Assert.Empty(_sheets.Written);
    }

    [Fact]
    public void Insert_NeedsAKeyNoRowHas()
    {
        Sales.Insert(new Order { OrderId = "A-4", Total = 3 });
        Assert.Equal(["A-4", null, 3m, null, false], _sheets.Sheets["Orders"][^1]);

        Assert.Contains("already has a row", Assert.ThrowsAny<Exception>(() => Sales.Insert(new Order { OrderId = "A-1" })).GetBaseException().Message);
        Assert.Contains("needs its OrderId", Assert.ThrowsAny<Exception>(() => Sales.Insert(new Order { Customer = "No key" })).GetBaseException().Message);
    }

    [Fact]
    public void RowNumbers_AreTheKeyOfASheetWithoutOne()
    {
        var added = Sales.Insert(new Note { Text = "four" });
        Assert.Equal(5, added.RowNumber);

        var two = Sales.Fetch<Note>(Key.Of(3));
        two.Text = "2";
        Sales.Update(two);
        Assert.Equal(["Notes!3.Text"], _sheets.Written);

        Sales.Delete<Note>([Key.Of(2), Key.Of(4)]);
        Assert.Equal(["2", "four"], Sales.Find<Note>(q => q.ToList()).Select(n => n.Text));
    }

    [Fact]
    public void Upsert_UpdatesAndAdds()
    {
        Sales.Upsert<Order>([new Order { OrderId = "A-1", Customer = "Acme", Total = 1, Placed = new DateOnly(2026, 1, 2), Paid = true }, new Order { OrderId = "B-1" }]);

        Assert.Equal(["Orders!2.Total"], _sheets.Written);
        Assert.Equal("B-1", _sheets.Sheets["Orders"][^1][0]);
    }

    [Fact]
    public void AMissingRow_IsNotFound()
    {
        Assert.Throws<RecordNotFoundException>(() => Sales.Fetch<Order>(Key.Of("Z")));
        Assert.Throws<RecordNotFoundException>(() => Sales.Update(new Order { OrderId = "Z" }));
        // A row number someone else's delete took away isn't added back as another row.
        Assert.Throws<RecordNotFoundException>(() => Sales.Upsert(new Note { RowNumber = 99, Text = "late" }));
    }

    [Fact]
    public void ARepeatedKey_IsntWritten()
    {
        _sheets.Sheets["Orders"].Add(["A-1", "Another", null, null, null]);
        var message = Assert.ThrowsAny<Exception>(() => Sales.Update(new Order { OrderId = "A-1" })).GetBaseException().Message;
        Assert.Contains("rows 2 and 6", message);
    }

    [Fact]
    public void ReadOnly_RefusesWrites()
    {
        var archive = _services.GetRequiredService<ArchiveProvider>();
        Assert.Equal(3, archive.Find<ArchivedNote>(q => q.ToList()).Count());
        Assert.ThrowsAny<ReadOnlyDataSourceException>(() => archive.Insert(new ArchivedNote { Text = "no" }));
        Assert.Equal(4, _sheets.Sheets["Notes"].Count);
    }

    [Fact]
    public void Reads_AreShared_UntilAWrite()
    {
        Sales.Find<Note>(q => q.ToList());
        Sales.Find<Note>(q => q.ToList());
        Assert.Equal(1, _sheets.Reads);

        Sales.Insert(new Note { Text = "new" });
        Assert.Equal(4, Sales.Find<Note>(q => q.ToList()).Count());
    }
}
