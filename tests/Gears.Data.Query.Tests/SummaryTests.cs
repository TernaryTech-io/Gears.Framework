using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gears.Data.Query.Tests;

/// <summary>Summarizing queries: groups (dates by year, month or day) and totals, on every dialect.</summary>
public class SummaryTests
{
    private static readonly QuerySource Order = new("Order", "Orders",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Region", "Region", QueryFieldType.Text),
        new QueryField("Total", "Total", QueryFieldType.Decimal, Nullable: false),
        new QueryField("Items", "Items", QueryFieldType.Integer, Nullable: false),
        new QueryField("Placed", "PlacedAt", QueryFieldType.DateTime)
    ]);

    /// <summary>Orders over 10, by month: how many, and their total; biggest months first, 12 of them.</summary>
    private static QueryModel ByMonth() => new()
    {
        Source = "Order",
        Filter = new FilterGroup { Children = [new FilterCondition { Field = "Total", Operator = FilterOperator.GreaterThan, Value = "10" }] },
        GroupBy = [new QueryGroup("Placed", DateBucket.Month)],
        Aggregates = [new QueryAggregate(AggregateFunction.Count), new QueryAggregate(AggregateFunction.Sum, "Total", "Revenue")],
        Sort = [new QuerySort("Revenue", Descending: true)],
        Take = 12
    };

    [Fact]
    public void Sqlite_groups_dates_as_text_and_counts_the_groups()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.Sqlite);

        Assert.Equal(
            """
            SELECT substr("PlacedAt", 1, 7) AS "Placed", COUNT(*) AS "Count", SUM(CAST("Total" AS REAL)) AS "Revenue"
            FROM "Orders"
            WHERE CAST("Total" AS REAL) > 10
            GROUP BY substr("PlacedAt", 1, 7)
            ORDER BY "Revenue" DESC
            LIMIT 12
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal([("Placed", QueryFieldType.Text), ("Count", QueryFieldType.Integer), ("Revenue", QueryFieldType.Decimal)],
            result.Columns.Select(c => (c.Name, c.Type)));
        Assert.Equal(
            "SELECT COUNT(*) FROM (SELECT substr(\"PlacedAt\", 1, 7) AS \"Placed\", COUNT(*) AS \"Count\", SUM(CAST(\"Total\" AS REAL)) AS \"Revenue\" FROM \"Orders\" WHERE CAST(\"Total\" AS REAL) > @p0 GROUP BY substr(\"PlacedAt\", 1, 7)) \"g\"",
            result.Command!.Count);
    }

    [Fact]
    public void PostgreSql_formats_utc_dates()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.PostgreSql);
        Assert.StartsWith("""SELECT to_char("PlacedAt" AT TIME ZONE 'UTC', 'YYYY-MM') AS "Placed", COUNT(*) AS "Count", SUM("Total") AS "Revenue" """.TrimEnd(), result.Text);
        Assert.Contains("""GROUP BY to_char("PlacedAt" AT TIME ZONE 'UTC', 'YYYY-MM')""", result.Text);
    }

    [Fact]
    public void SqlServer_averages_whole_numbers_as_floats_and_pages_without_a_sort()
    {
        var query = new QueryModel
        {
            Source = "Order",
            GroupBy = [new QueryGroup("Region"), new QueryGroup("Placed", DateBucket.Year)],
            Aggregates = [new QueryAggregate(AggregateFunction.Average, "Items"), new QueryAggregate(AggregateFunction.Maximum, "Total")],
            Skip = 10,
            Take = 5
        };
        var result = QueryTranslator.Translate(query, Order, QueryDialect.SqlServer);
        Assert.Equal(
            """
            SELECT [Region] AS [Region], CONVERT(char(4), [PlacedAt], 126) AS [Placed], AVG(CAST([Items] AS FLOAT)) AS [Average of Items], MAX([Total]) AS [Maximum of Total]
            FROM [Orders]
            GROUP BY [Region], CONVERT(char(4), [PlacedAt], 126)
            ORDER BY (SELECT NULL)
            OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY
            """.ReplaceLineEndings("\n"), result.Text);
        // The count's subquery has no ORDER BY, which SQL Server refuses there.
        Assert.DoesNotContain("ORDER BY", result.Command!.Count);
        Assert.Equal(QueryFieldType.Double, result.Columns[2].Type);
    }

    [Fact]
    public void MySql_formats_dates_and_counts_values()
    {
        var query = new QueryModel
        {
            Source = "Order",
            GroupBy = [new QueryGroup("Placed", DateBucket.Day)],
            Aggregates = [new QueryAggregate(AggregateFunction.Count, "Region")]
        };
        var result = QueryTranslator.Translate(query, Order, QueryDialect.MySql);
        Assert.Equal("SELECT DATE_FORMAT(`PlacedAt`, '%Y-%m-%d') AS `Placed`, COUNT(`Region`) AS `Count of Region`\nFROM `Orders`\nGROUP BY DATE_FORMAT(`PlacedAt`, '%Y-%m-%d')", result.Text);
    }

    [Fact]
    public void Snowflake_formats_date_groups()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.Snowflake);

        Assert.StartsWith(
            """SELECT TO_CHAR("PlacedAt", 'YYYY-MM') AS "Placed", COUNT(*) AS "Count", SUM("Total") AS "Revenue" """.TrimEnd(),
            result.Text);
        Assert.Contains("""GROUP BY TO_CHAR("PlacedAt", 'YYYY-MM')""", result.Text);
        Assert.EndsWith("LIMIT 12", result.Text);
    }

    [Fact]
    public void Cosmos_groups_dates_and_counts_groups()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.Cosmos);

        Assert.Equal(
            """
            SELECT SUBSTRING(c.PlacedAt, 0, 7) AS Placed, COUNT(1) AS Count, SUM(c.Total) AS Revenue
            FROM c
            WHERE c.Total > 10
            GROUP BY SUBSTRING(c.PlacedAt, 0, 7)
            ORDER BY Revenue DESC
            OFFSET 0 LIMIT 12
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(
            "SELECT VALUE COUNT(1) FROM (SELECT SUBSTRING(c.PlacedAt, 0, 7) AS Placed, COUNT(1) AS Count, SUM(c.Total) AS Revenue FROM c WHERE c.Total > @p0 GROUP BY SUBSTRING(c.PlacedAt, 0, 7)) AS grouped",
            result.Command!.Count);
    }

    [Fact]
    public void DuckDb_groups_dates_with_strftime()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.DuckDb);

        Assert.Contains("strftime(\"PlacedAt\", '%Y-%m') AS \"Placed\"", result.Text);
        Assert.Contains("""GROUP BY strftime("PlacedAt", '%Y-%m')""", result.Text);
        Assert.EndsWith("LIMIT 12", result.Text);
    }

    [Fact]
    public void Totals_without_groups_are_one_row()
    {
        var query = new QueryModel { Source = "Order", Aggregates = [new QueryAggregate(AggregateFunction.Count), new QueryAggregate(AggregateFunction.Minimum, "Placed")] };
        var result = QueryTranslator.Translate(query, Order, QueryDialect.PostgreSql);
        Assert.Equal("SELECT COUNT(*) AS \"Count\", MIN(\"PlacedAt\") AS \"Minimum of Placed\"\nFROM \"Orders\"", result.Text);
        Assert.Equal(QueryFieldType.DateTime, result.Columns[1].Type);
    }

    [Fact]
    public void MongoDb_writes_an_aggregate_pipeline()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.MongoDb);
        Assert.Null(result.Mongo);
        var spec = result.MongoAggregate!;
        Assert.Equal(("Orders", 0, 12), (spec.Collection, spec.Skip, spec.Limit));
        var pipeline = JsonNode.Parse(spec.Pipeline)!.AsArray();
        Assert.Equal(3, pipeline.Count);
        Assert.Equal("""{"Total":{"$gt":{"$numberDecimal":"10"}}}""", pipeline[0]!["$match"]!.ToJsonString());
        Assert.Equal("""{"_id":{"g0":{"$dateToString":{"format":"%Y-%m","date":"$PlacedAt"}}},"a0":{"$sum":1},"a1":{"$sum":"$Total"}}""",
            pipeline[1]!["$group"]!.ToJsonString());
        Assert.Equal("""{"_id":0,"Placed":"$_id.g0","Count":"$a0","Revenue":"$a1"}""", pipeline[2]!["$project"]!.ToJsonString());
        Assert.Equal("""{"Revenue":-1}""", spec.Sort);

        // The text is a runnable aggregate command, with the sort and paging.
        var command = JsonNode.Parse(result.Text)!;
        Assert.Equal("Orders", command["aggregate"]!.GetValue<string>());
        Assert.Equal(5, command["pipeline"]!.AsArray().Count);
    }

    [Fact]
    public void MongoDb_counts_values_that_are_there()
    {
        var query = new QueryModel { Source = "Order", Aggregates = [new QueryAggregate(AggregateFunction.Count, "Region")] };
        var group = JsonNode.Parse(QueryTranslator.Translate(query, Order, QueryDialect.MongoDb).MongoAggregate!.Pipeline)!.AsArray()[0]!["$group"]!;
        Assert.Equal("""{"_id":null,"a0":{"$sum":{"$cond":[{"$gt":["$Region",null]},1,0]}}}""", group.ToJsonString());
    }

    [Fact]
    public void LiteDb_selects_the_matching_documents_to_summarize()
    {
        var result = QueryTranslator.Translate(ByMonth(), Order, QueryDialect.LiteDb);
        Assert.Equal("SELECT $.PlacedAt, $.Total\nFROM Orders\nWHERE $.Total > DECIMAL('10')", result.Text);
        Assert.Single(result.Warnings);
        var summary = result.Summary!;
        Assert.Equal([new SummaryGroup("PlacedAt", DateBucket.Month)], summary.Groups);
        Assert.Equal([new SummaryAggregate(AggregateFunction.Count, null), new SummaryAggregate(AggregateFunction.Sum, "Total")], summary.Aggregates);
        Assert.Equal([new SummarySort(2, true)], summary.Sort);
        Assert.Equal(12, summary.Take);
    }

    [Theory]
    [InlineData("""{"source":"Order","aggregates":[{"function":"Sum","field":"Region"}]}""", "Region (text) can't have a sum.")]
    [InlineData("""{"source":"Order","aggregates":[{"function":"Average"}]}""", "Average needs a field.")]
    [InlineData("""{"source":"Order","groupBy":[{"field":"Region","bucket":"Month"}]}""", "Region isn't a date, so it can't be grouped by month.")]
    [InlineData("""{"source":"Order","groupBy":[{"field":"Region"}],"sort":[{"field":"Total"}]}""", "Sort by a group or a total; Total is neither.")]
    [InlineData("""{"source":"Order","groupBy":[{"field":"Region"}],"aggregates":[{"function":"Count","name":"region"}]}""", "Two columns are named Region. Name the totals apart.")]
    [InlineData("""{"source":"Order","aggregates":[{"function":"Count","name":"a.b"}]}""", "A column can't be named a.b: no dots, no leading $, at most 60 characters.")]
    public void Summaries_that_dont_fit_are_refused(string json, string message)
    {
        var query = JsonSerializer.Deserialize<QueryModel>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(message, Assert.Throws<QueryException>(() => QueryTranslator.Translate(query, Order, QueryDialect.PostgreSql)).Message);
    }

    [Fact]
    public void The_summarizer_groups_and_totals_in_memory()
    {
        var records = new (string Region, decimal Total, long Items, DateTime Placed)[]
        {
            ("West", 10.5m, 1, new DateTime(2026, 10, 3)),
            ("West", 20m, 3, new DateTime(2026, 11, 1)),
            ("East", 5m, 2, new DateTime(2026, 11, 2)),
            ("West", 1m, 2, new DateTime(2026, 11, 20))
        };
        var summary = new QuerySummary(
            [new SummaryGroup("Region", null), new SummaryGroup("Placed", DateBucket.Month)],
            [new SummaryAggregate(AggregateFunction.Count, null), new SummaryAggregate(AggregateFunction.Sum, "Total"),
             new SummaryAggregate(AggregateFunction.Average, "Items"), new SummaryAggregate(AggregateFunction.Maximum, "Placed")],
            [new SummarySort(3, true)], 0, 2);
        var (rows, total) = QuerySummarizer.Summarize(summary, records.Select(r => (Func<string, object?>)(name => name switch
        {
            "Region" => r.Region, "Total" => r.Total, "Items" => r.Items, _ => r.Placed
        })));

        Assert.Equal(3, total);
        Assert.Equal(2, rows.Count);
        Assert.Equal(["West", "2026-11", 2L, 21m, 2.5, new DateTime(2026, 11, 20)], rows[0]);
        Assert.Equal(["West", "2026-10", 1L, 10.5m, 1.0, new DateTime(2026, 10, 3)], rows[1]);
    }

    [Fact]
    public void The_summarizer_counts_nothing_as_zero()
    {
        var summary = new QuerySummary([], [new SummaryAggregate(AggregateFunction.Count, null), new SummaryAggregate(AggregateFunction.Sum, "Total")], [], 0, null);
        var (rows, total) = QuerySummarizer.Summarize(summary, []);
        Assert.Equal(1, total);
        Assert.Equal([0L, null], rows[0]);
    }
}
