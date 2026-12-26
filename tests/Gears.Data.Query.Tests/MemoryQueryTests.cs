namespace Gears.Data.Query.Tests;

/// <summary>Queries over records in memory: filters, sorts, pages and summaries, as <see cref="LinqTranslator"/> would.</summary>
public class MemoryQueryTests
{
    private static readonly QuerySource Customer = new("Customer", "Customer",
    [
        new QueryField("Name", "Name", QueryFieldType.Text),
        new QueryField("City", "City", QueryFieldType.Text),
        new QueryField("Spent", "Spent", QueryFieldType.Decimal),
        new QueryField("Orders", "Orders", QueryFieldType.Integer),
        new QueryField("Joined", "Joined", QueryFieldType.Date)
    ]);

    private static readonly object?[][] Rows =
    [
        ["Ada Lovelace", "London", 1200.50m, 4, new DateOnly(2026, 1, 5)],
        ["Alan Turing", "Manchester", 340m, 1, new DateOnly(2026, 2, 11)],
        ["Grace Hopper", null, null, 7, new DateOnly(2026, 2, 20)],
        ["Edsger Dijkstra", "Austin", 88m, 2, null]
    ];

    private static IEnumerable<Func<string, object?>> Records()
    {
        var index = Customer.Fields.Select((f, i) => (f.StoredName, i)).ToDictionary(p => p.StoredName, p => p.i);
        return Rows.Select(r => (Func<string, object?>)(name => r[index[name]]));
    }

    private static FilterGroup Where(params FilterNode[] children) => new() { Children = [.. children] };

    [Fact]
    public void Filters_ignore_case_and_skip_rows_without_a_value()
    {
        var query = new QueryModel
        {
            Source = "Customer",
            Columns = ["Name"],
            Filter = Where(
                new FilterCondition { Field = "City", Operator = FilterOperator.NotEquals, Value = "LONDON" },
                new FilterCondition { Field = "Orders", Operator = FilterOperator.GreaterThanOrEqual, Value = "1" })
        };
        var result = MemoryQuery.Run(query, Customer, Records());

        // Grace has no city, so NotEquals doesn't match her, as in SQL.
        Assert.Equal(["Alan Turing", "Edsger Dijkstra"], result.Rows.Select(r => (string?)r[0]));
        Assert.Equal(2, result.Total);
        Assert.Equal(["Name"], result.Columns.Select(c => c.Name));
    }

    [Fact]
    public void Any_groups_dates_and_empty_values()
    {
        var query = new QueryModel
        {
            Source = "Customer",
            Columns = ["Name"],
            Filter = new FilterGroup
            {
                Logic = FilterLogic.Or,
                Children =
                [
                    new FilterCondition { Field = "Joined", Operator = FilterOperator.Between, Values = ["2026-02-01", "2026-02-15"] },
                    new FilterCondition { Field = "Spent", Operator = FilterOperator.IsEmpty },
                    new FilterCondition { Field = "Name", Operator = FilterOperator.StartsWith, Value = "ada" }
                ]
            }
        };
        var result = MemoryQuery.Run(query, Customer, Records());
        Assert.Equal(["Ada Lovelace", "Alan Turing", "Grace Hopper"], result.Rows.Select(r => (string?)r[0]));
    }

    [Fact]
    public void Sorts_with_empty_values_first_and_pages()
    {
        var query = new QueryModel { Source = "Customer", Sort = [new QuerySort("Spent", Descending: false)], Skip = 1, Take = 2 };
        var result = MemoryQuery.Run(query, Customer, Records());

        Assert.Equal(4, result.Total);
        Assert.Equal(["Edsger Dijkstra", "Alan Turing"], result.Rows.Select(r => (string?)r[0]));
        Assert.Equal(5, result.Columns.Count);
    }

    [Fact]
    public void Summarizes_the_matching_records()
    {
        var query = new QueryModel
        {
            Source = "Customer",
            Filter = Where(new FilterCondition { Field = "Joined", Operator = FilterOperator.IsNotEmpty }),
            GroupBy = [new QueryGroup("Joined", DateBucket.Month)],
            Aggregates = [new QueryAggregate(AggregateFunction.Count), new QueryAggregate(AggregateFunction.Sum, "Orders", "Ordered")],
            Sort = [new QuerySort("Joined", Descending: true)]
        };
        var result = MemoryQuery.Run(query, Customer, Records());

        Assert.Equal(["Joined", "Count", "Ordered"], result.Columns.Select(c => c.Name));
        Assert.Equal(2, result.Total);
        Assert.Equal("2026-02", result.Rows[0][0]);
        Assert.Equal(2L, Convert.ToInt64(result.Rows[0][1]));
        Assert.Equal(8m, Convert.ToDecimal(result.Rows[0][2]));
    }

    [Fact]
    public void A_field_the_source_does_not_have_is_refused()
    {
        var query = new QueryModel { Source = "Customer", Columns = ["Email"] };
        Assert.Throws<QueryException>(() => MemoryQuery.Run(query, Customer, Records()));
    }
}
