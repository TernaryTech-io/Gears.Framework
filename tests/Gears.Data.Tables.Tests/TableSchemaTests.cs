namespace Gears.Data.Tables.Tests;

public class TableSchemaTests
{
    private static TableData Table(string[] columns, params object?[][] rows)
        => new(columns, [.. rows.Select((r, i) => new TableRow(i + 2, columns.Zip(r).ToDictionary(p => p.First, p => p.Second)))]);

    [Fact]
    public void Describe_TellsTypesFromValues()
    {
        var columns = TableSchema.Describe(Table(["Count", "Price", "Day", "At", "Mixed", "Done", "Empty"],
            [1m, 1m, new DateTime(2026, 1, 1), new DateTime(2026, 1, 1), 1m, true, null],
            [2d, 1.5m, new DateTime(2026, 1, 2), new DateTime(2026, 1, 1, 9, 30, 0), "x", false, ""]));

        Assert.Equal([TableValueType.Integer, TableValueType.Decimal, TableValueType.Date, TableValueType.DateTime, TableValueType.Text, TableValueType.Boolean, TableValueType.Text],
            columns.Select(c => c.Type));
        Assert.Equal([false, false, false, false, false, false, true], columns.Select(c => c.Nullable));
    }

    [Theory]
    [InlineData("Orders", new[] { "Customer ID", "Order ID" }, "Order ID")]
    [InlineData("Orders", new[] { "OrderId", "Id" }, "Id")]
    [InlineData("People", new[] { "name", "uuid" }, "uuid")]
    // Unique, but not named as a key: next week two may be the same.
    [InlineData("People", new[] { "Name", "Paid" }, null)]
    [InlineData("Orders", new[] { "customer_id" }, null)]
    public void KeyOf_TakesAColumnNamedAsOne(string table, string[] columns, string? expected)
    {
        var data = Table(columns, [.. columns.Select((_, i) => (object?)$"a{i}")], [.. columns.Select((_, i) => (object?)$"b{i}")]);
        Assert.Equal(expected, TableSchema.KeyOf(table, TableSchema.Describe(data))?.Name);
    }

    [Fact]
    public void KeyOf_NeedsEveryValueAndNoTwoTheSame()
    {
        Assert.Null(TableSchema.KeyOf("Orders", TableSchema.Describe(Table(["Id"], [1m], [1m]))));
        Assert.Null(TableSchema.KeyOf("Orders", TableSchema.Describe(Table(["Id"], [1m], [null]))));
        Assert.Null(TableSchema.KeyOf("Orders", TableSchema.Describe(Table(["Id"]))));
    }

    [Fact]
    public void Header_NamesColumnsByPosition()
        => Assert.Equal([("Name", 0), ("Unit Price", 2), ("Name2", 3)], TableSchema.Header(["Name ", null, "Unit\nPrice", "name"]).Select(h => (h.Name == "name2" ? "Name2" : h.Name, h.Index)));

    [Theory]
    [InlineData("2026-05-06", typeof(DateOnly?))]
    [InlineData("not a date", typeof(DateTime))]
    [InlineData("2.5", typeof(int))]
    [InlineData("12", typeof(int?))]
    [InlineData("yes", typeof(bool))]
    public void To_ReadsTextOrGivesNothing(string text, Type type)
    {
        object? expected = text switch { "2026-05-06" => new DateOnly(2026, 5, 6), "12" => 12, "yes" => true, _ => null };
        Assert.Equal(expected, TableValues.To(text, type));
    }

    [Fact]
    public void To_KeepsNumbersAsTheyReadInText()
    {
        Assert.Equal("1200", TableValues.To(1200.0m, typeof(string)));
        Assert.Equal(7L, TableValues.To(7m, typeof(long)));
    }

    [Fact]
    public void Serials_AreDaysSinceTheSpreadsheetEpoch()
    {
        var date = new DateTime(2026, 12, 29, 13, 45, 30);
        Assert.Equal(46385, Math.Floor(TableValues.ToSerial(date)));
        Assert.Equal(date, TableValues.FromSerial(TableValues.ToSerial(date)));
        Assert.Null(TableValues.FromSerial(1e12));
    }

    [Fact]
    public async Task Reads_AreKeptForAWhile_AndFailuresArent()
    {
        var sheets = new MemorySheets { Sheets = { ["A"] = [["X"], ["1"]] } };
        var time = new Clock();
        var reads = new TableReads(time: time);
        await reads.ReadAsync(sheets, "c", "A");
        await reads.ReadAsync(sheets, "c", "A");
        Assert.Equal(1, sheets.Reads);
        time.Now += TableReads.DefaultKeep;
        await reads.ReadAsync(sheets, "c", "A");
        Assert.Equal(2, sheets.Reads);

        await Assert.ThrowsAnyAsync<Exception>(() => reads.ReadAsync(sheets, "c", "B"));
        sheets.Sheets["B"] = [["X"]];
        Assert.Empty((await reads.ReadAsync(sheets, "c", "B")).Rows);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
