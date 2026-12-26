namespace Gears.Data.Query.Tests;

public class JoinTests
{
    private static readonly QuerySource Order = new("Order", "Orders",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Number", "Number", QueryFieldType.Text, Nullable: false),
        new QueryField("Total", "Total", QueryFieldType.Decimal, Nullable: false),
        new QueryField("CustomerId", "CustomerId", QueryFieldType.Key)
    ]);

    // Name is stored under another column.
    private static readonly QuerySource Customer = new("Customer", "Customers",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Name", "CustomerName", QueryFieldType.Text, Nullable: false),
        new QueryField("Region", "Region", QueryFieldType.Text),
        new QueryField("Number", "Number", QueryFieldType.Integer, Nullable: false)
    ]);

    private static readonly QuerySource Line = new("Line", "Lines",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Product", "Product", QueryFieldType.Text, Nullable: false),
        new QueryField("Quantity", "Quantity", QueryFieldType.Integer, Nullable: false),
        new QueryField("OrderId", "OrderId", QueryFieldType.Key)
    ]);

    // An unrelated price list, matched by a number of another type.
    private static readonly QuerySource Account = new("Account", "Accounts",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Code", "Code", QueryFieldType.Decimal, Nullable: false),
        new QueryField("Owner", "Owner", QueryFieldType.Text)
    ], Schema: "crm");

    private static readonly QuerySource[] Sources = [Order, Customer, Line, Account];

    /// <summary>Order › Customer, along its has one.</summary>
    private static QueryJoin ToCustomer(JoinKind kind = JoinKind.Inner) => new()
    {
        Name = "Customer",
        Source = "Customer",
        Kind = kind,
        Relation = "Customer",
        On = [new JoinMatch("CustomerId", "Id")]
    };

    /// <summary>Order › Lines, the many side: each line keeps its order's key.</summary>
    private static QueryJoin ToLines(JoinKind kind = JoinKind.Inner) => new()
    {
        Name = "Lines",
        Source = "Line",
        Kind = kind,
        On = [new JoinMatch("Id", "OrderId")]
    };

    [Fact]
    public void A_has_one_join_reads_both_tables_under_their_names()
    {
        var query = new QueryModel
        {
            Source = "Order",
            Joins = [ToCustomer()],
            Columns = ["Number", "Customer.Name", "Total"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Customer.Region", Operator = FilterOperator.Equals, Value = "North" }] },
            Sort = [new QuerySort("Customer.Name"), new QuerySort("Order.Total", Descending: true)],
            Take = 10
        };

        var result = QueryTranslator.Translate(query, Sources, QueryDialect.PostgreSql);

        Assert.Equal(
            """
            SELECT "Order"."Number", "Customer"."CustomerName" AS "Customer.Name", "Order"."Total"
            FROM "Orders" AS "Order"
            INNER JOIN "Customers" AS "Customer" ON "Order"."CustomerId" = "Customer"."Id"
            WHERE "Customer"."Region" = 'North'
            ORDER BY "Customer"."CustomerName", "Order"."Total" DESC
            LIMIT 10
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(["Number", "Customer.Name", "Total"], result.Columns.Select(c => c.Name));
        Assert.Equal(
            "SELECT COUNT(*) FROM \"Orders\" AS \"Order\" INNER JOIN \"Customers\" AS \"Customer\" ON \"Order\".\"CustomerId\" = \"Customer\".\"Id\" WHERE \"Customer\".\"Region\" = @p0",
            result.Command!.Count);
        Assert.Equal(["North"], result.Command.Parameters.Select(p => p.Value));
    }

    [Theory]
    [InlineData(QueryDialect.SqlServer, "FROM [Orders] AS [Order]\nLEFT JOIN [Customers] AS [Customer] ON [Order].[CustomerId] = [Customer].[Id]")]
    [InlineData(QueryDialect.MySql, "FROM `Orders` AS `Order`\nLEFT JOIN `Customers` AS `Customer` ON `Order`.`CustomerId` = `Customer`.`Id`")]
    [InlineData(QueryDialect.Sqlite, "FROM \"Orders\" AS \"Order\"\nLEFT JOIN \"Customers\" AS \"Customer\" ON \"Order\".\"CustomerId\" = \"Customer\".\"Id\"")]
    [InlineData(QueryDialect.PostgreSql, "FROM \"Orders\" AS \"Order\"\nLEFT JOIN \"Customers\" AS \"Customer\" ON \"Order\".\"CustomerId\" = \"Customer\".\"Id\"")]
    [InlineData(QueryDialect.Snowflake, "FROM \"Orders\" AS \"Order\"\nLEFT JOIN \"Customers\" AS \"Customer\" ON \"Order\".\"CustomerId\" = \"Customer\".\"Id\"")]
    public void Every_sql_dialect_joins(QueryDialect dialect, string from)
    {
        var query = new QueryModel { Source = "Order", Joins = [ToCustomer(JoinKind.Left)] };

        var result = QueryTranslator.Translate(query, Sources, dialect);

        Assert.Contains(from, result.Text);
        // Keys are compared as stored on both sides, so a key filter on the join is a parameter of the key's form.
        var key = new string('a', 24);
        query.Filter = new FilterGroup { Children = [new FilterCondition { Field = "Customer.Id", Operator = FilterOperator.Equals, Value = key }] };
        var parameter = QueryTranslator.Translate(query, Sources, dialect).Command!.Parameters.Single().Value;
        Assert.Equal(dialect == QueryDialect.PostgreSql ? key : (object)Convert.FromHexString(key), parameter);
    }

    [Fact]
    public void Without_columns_a_join_adds_its_fields_after_the_main_sources()
    {
        var result = QueryTranslator.Translate(new QueryModel { Source = "Order", Joins = [ToCustomer(JoinKind.Left)] }, Sources, QueryDialect.PostgreSql);

        Assert.Equal(["Id", "Number", "Total", "CustomerId", "Customer.Id", "Customer.Name", "Customer.Region", "Customer.Number"],
            result.Columns.Select(c => c.Name));
        // A left join's fields can be empty, even those its source requires.
        Assert.All(result.Columns.Where(c => c.Name.StartsWith("Customer.")), c => Assert.True(c.Nullable));
        Assert.StartsWith("SELECT \"Order\".\"Id\", \"Order\".\"Number\", \"Order\".\"Total\", \"Order\".\"CustomerId\", \"Customer\".\"Id\" AS \"Customer.Id\", \"Customer\".\"CustomerName\" AS \"Customer.Name\"", result.Text);

        var inner = QueryTranslator.Translate(new QueryModel { Source = "Order", Joins = [ToCustomer()] }, Sources, QueryDialect.PostgreSql);
        Assert.False(inner.Columns.Single(c => c.Name == "Customer.Name").Nullable);
    }

    [Fact]
    public void A_join_to_the_many_side_can_be_grouped_and_totalled()
    {
        var query = new QueryModel
        {
            Source = "Order",
            Joins = [ToCustomer(), ToLines(JoinKind.Left)],
            GroupBy = [new QueryGroup("Customer.Region")],
            Aggregates = [new QueryAggregate(AggregateFunction.Sum, "Lines.Quantity"), new QueryAggregate(AggregateFunction.Count, "Lines.Id", "Lines")],
            Sort = [new QuerySort("Sum of Lines.Quantity", Descending: true)]
        };

        var result = QueryTranslator.Translate(query, Sources, QueryDialect.SqlServer);

        Assert.Equal(
            """
            SELECT [Customer].[Region] AS [Customer.Region], SUM([Lines].[Quantity]) AS [Sum of Lines.Quantity], COUNT([Lines].[Id]) AS [Lines]
            FROM [Orders] AS [Order]
            INNER JOIN [Customers] AS [Customer] ON [Order].[CustomerId] = [Customer].[Id]
            LEFT JOIN [Lines] AS [Lines] ON [Order].[Id] = [Lines].[OrderId]
            GROUP BY [Customer].[Region]
            ORDER BY [Sum of Lines.Quantity] DESC
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(["Customer.Region", "Sum of Lines.Quantity", "Lines"], result.Columns.Select(c => c.Name));
        Assert.StartsWith("SELECT COUNT(*) FROM (SELECT [Customer].[Region] AS [Customer.Region]", result.Command!.Count);
    }

    [Fact]
    public void A_source_joins_twice_and_joins_chain()
    {
        // Each order's customer, and the other orders of that customer (Customer › Orders), by another name.
        var query = new QueryModel
        {
            Source = "Order",
            Joins =
            [
                ToCustomer(),
                new QueryJoin { Name = "Others", Source = "Order", From = "Customer", Kind = JoinKind.Left, On = [new JoinMatch("Id", "CustomerId")] }
            ],
            Columns = ["Number", "Others.Number"]
        };

        var result = QueryTranslator.Translate(query, Sources, QueryDialect.PostgreSql);

        Assert.Contains(
            """
            FROM "Orders" AS "Order"
            INNER JOIN "Customers" AS "Customer" ON "Order"."CustomerId" = "Customer"."Id"
            LEFT JOIN "Orders" AS "Others" ON "Customer"."Id" = "Others"."CustomerId"
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.StartsWith("SELECT \"Order\".\"Number\", \"Others\".\"Number\" AS \"Others.Number\"", result.Text);
    }

    [Fact]
    public void A_manual_join_matches_numbers_of_other_types_and_several_pairs()
    {
        // Customer.Number (whole) with Account.Code (decimal), and the name with the owner; Account is in a schema.
        var query = new QueryModel
        {
            Source = "Customer",
            Joins = [new QueryJoin { Name = "Account", Source = "Account", On = [new JoinMatch("Number", "Code"), new JoinMatch("Name", "Owner")] }],
            Columns = ["Name", "Account.Code"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Account.Code", Operator = FilterOperator.GreaterThan, Value = "10" }] }
        };

        var sqlite = QueryTranslator.Translate(query, Sources, QueryDialect.Sqlite);

        // SQLite keeps decimals as text: compared as REAL, in the match too.
        Assert.Contains(
            "INNER JOIN \"crm\".\"Accounts\" AS \"Account\" ON \"Customer\".\"Number\" = CAST(\"Account\".\"Code\" AS REAL) AND \"Customer\".\"CustomerName\" = \"Account\".\"Owner\"",
            sqlite.Text);
        Assert.Contains("WHERE CAST(\"Account\".\"Code\" AS REAL) > 10", sqlite.Text);
        Assert.Contains("FROM \"Customers\" AS \"Customer\"", QueryTranslator.Translate(query, Sources, QueryDialect.PostgreSql).Text);
        Assert.Contains("INNER JOIN [crm].[Accounts] AS [Account]", QueryTranslator.Translate(query, Sources, QueryDialect.SqlServer).Text);
    }

    [Fact]
    public void Queries_without_joins_are_written_as_before()
    {
        var result = QueryTranslator.Translate(new QueryModel { Source = "Customer", Columns = ["Name"], Take = 1 }, Sources, QueryDialect.PostgreSql);

        Assert.Equal("SELECT \"CustomerName\" AS \"Name\"\nFROM \"Customers\"\nLIMIT 1", result.Text);
    }

    public static TheoryData<string, QueryModel> Wrong => new()
    {
        { "Two parts of the query are named Customer", new() { Source = "Order", Joins = [ToCustomer(), ToCustomer()] } },
        { "Two parts of the query are named order", new() { Source = "Order", Joins = [new() { Name = "order", Source = "Order", On = [new("Id", "Id")] }] } },
        { "Every join needs a name", new() { Source = "Order", Joins = [new() { Source = "Customer", On = [new("CustomerId", "Id")] }] } },
        { "A join can't be named Cust.omer", new() { Source = "Order", Joins = [new() { Name = "Cust.omer", Source = "Customer", On = [new("CustomerId", "Id")] }] } },
        { "There's no source Supplier for Supplier to join", new() { Source = "Order", Joins = [new() { Name = "Supplier", Source = "Supplier", On = [new("CustomerId", "Id")] }] } },
        { "Customer follows Customer, but its fields weren't matched", new() { Source = "Order", Joins = [new() { Name = "Customer", Source = "Customer", Relation = "Customer" }] } },
        { "Choose the fields Customer matches on", new() { Source = "Order", Joins = [new() { Name = "Customer", Source = "Customer" }] } },
        { "Lines is joined to Customer, which isn't an earlier join", new() { Source = "Order", Joins = [new() { Name = "Lines", Source = "Line", From = "Customer", On = [new("Id", "OrderId")] }, ToCustomer()] } },
        { "Order has no field Client for Customer to match", new() { Source = "Order", Joins = [new() { Name = "Customer", Source = "Customer", On = [new("Client", "Id")] }] } },
        { "Customer has no field Key for Customer to match", new() { Source = "Order", Joins = [new() { Name = "Customer", Source = "Customer", On = [new("CustomerId", "Key")] }] } },
        { "Customer can't match Number (text) with Customer.Number (whole number)", new() { Source = "Order", Joins = [new() { Name = "Customer", Source = "Customer", On = [new("Number", "Number")] }] } },
        { "There's no join Client for Client.Name", new() { Source = "Order", Joins = [ToCustomer()], Columns = ["Client.Name"] } },
        { "Customer (Customer) has no field Email", new() { Source = "Order", Joins = [ToCustomer()], Sort = [new("Customer.Email")] } },
        { "There's no source Shipment", new() { Source = "Shipment" } }
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_join_that_does_not_fit_says_why(string message, QueryModel query)
    {
        var error = Assert.Throws<QueryException>(() => QueryTranslator.Translate(query, Sources, QueryDialect.PostgreSql));
        Assert.StartsWith(message, error.Message);
    }

    [Fact]
    public void A_name_given_to_a_total_is_still_checked()
    {
        var query = new QueryModel { Source = "Order", Joins = [ToLines()], Aggregates = [new QueryAggregate(AggregateFunction.Sum, "Lines.Quantity", "Lines.Sum")] };

        Assert.StartsWith("A column can't be named Lines.Sum", Assert.Throws<QueryException>(() => QueryTranslator.Translate(query, Sources, QueryDialect.PostgreSql)).Message);
    }

    [Fact]
    public void MongoDb_joins_with_lookups_in_an_aggregate()
    {
        var query = new QueryModel
        {
            Source = "Order",
            Joins = [ToCustomer(JoinKind.Left), ToLines()],
            Columns = ["Number", "Customer.Name"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Customer.Region", Operator = FilterOperator.Equals, Value = "North" }] },
            Sort = [new QuerySort("Customer.Name"), new QuerySort("Total", Descending: true)],
            Take = 10
        };

        var result = QueryTranslator.Translate(query, Sources, QueryDialect.MongoDb);

        var command = System.Text.Json.Nodes.JsonNode.Parse(result.Text)!;
        Assert.Equal("Orders", command["aggregate"]!.GetValue<string>());
        var stages = command["pipeline"]!.AsArray().Select(s => s!.AsObject().Single().Key).ToList();
        // The filter names a joined field, so it follows the joins.
        Assert.Equal(["$lookup", "$unwind", "$lookup", "$unwind", "$match", "$project", "$sort", "$limit"], stages);
        var customer = command["pipeline"]![0]!["$lookup"]!;
        Assert.Equal("Customers", customer["from"]!.GetValue<string>());
        Assert.Equal("$CustomerId", customer["let"]!["v0"]!.GetValue<string>());
        Assert.Equal("__Customer", customer["as"]!.GetValue<string>());
        Assert.Equal("""[{"$gt":["$$v0",null]},{"$eq":["$Id","$$v0"]}]""", customer["pipeline"]![0]!["$match"]!["$expr"]!["$and"]!.ToJsonString());
        Assert.True(command["pipeline"]![1]!["$unwind"]!["preserveNullAndEmptyArrays"]!.GetValue<bool>());
        Assert.False(command["pipeline"]![3]!["$unwind"]!["preserveNullAndEmptyArrays"]!.GetValue<bool>());
        Assert.Equal("""{"__Customer.Region":"North"}""", command["pipeline"]![4]!["$match"]!.ToJsonString());
        // Columns by alias, and the sort by Total (not a column) gets its own.
        Assert.Equal("""{"_id":0,"c0":"$Number","c1":"$__Customer.CustomerName","s1":"$Total"}""", command["pipeline"]![5]!["$project"]!.ToJsonString());
        Assert.Equal("""{"c1":1,"s1":-1}""", command["pipeline"]![6]!["$sort"]!.ToJsonString());
        Assert.Equal(["Number", "Customer.Name"], result.Columns.Select(c => c.Name));
        Assert.Equal(["c0", "c1"], result.Columns.Select(c => c.StoredName));
        Assert.Null(result.Mongo);
        Assert.Equal("""{"c1":1,"s1":-1}""", result.MongoAggregate!.Sort);
        Assert.Equal(10, result.MongoAggregate.Limit);
    }

    [Fact]
    public void MongoDb_filters_first_when_only_the_main_fields_are_named_and_groups_over_joins()
    {
        var query = new QueryModel
        {
            Source = "Customer",
            Joins = [new QueryJoin { Name = "Account", Source = "Account", On = [new JoinMatch("Number", "Code"), new JoinMatch("Name", "Owner")] }],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Region", Operator = FilterOperator.Equals, Value = "North" }] },
            GroupBy = [new QueryGroup("Region")],
            Aggregates = [new QueryAggregate(AggregateFunction.Sum, "Account.Code")],
            Sort = [new QuerySort("Sum of Account.Code", Descending: true)]
        };

        var command = System.Text.Json.Nodes.JsonNode.Parse(QueryTranslator.Translate(query, Sources, QueryDialect.MongoDb).Text)!;
        var pipeline = command["pipeline"]!.AsArray();

        Assert.Equal(["$match", "$lookup", "$unwind", "$group", "$project", "$sort"], pipeline.Select(s => s!.AsObject().Single().Key));
        Assert.Equal("""{"v0":"$Number","v1":"$CustomerName"}""", pipeline[1]!["$lookup"]!["let"]!.ToJsonString());
        Assert.Equal("""{"_id":{"g0":"$Region"},"a0":{"$sum":"$__Account.Code"}}""", pipeline[3]!["$group"]!.ToJsonString());
        Assert.Equal("""{"_id":0,"c0":"$_id.g0","c1":"$a0"}""", pipeline[4]!["$project"]!.ToJsonString());
        Assert.Equal("""{"c1":-1}""", pipeline[5]!["$sort"]!.ToJsonString());
    }

    [Fact]
    public void LiteDb_reads_each_collection_to_join_in_memory()
    {
        var query = new QueryModel { Source = "Order", Joins = [ToCustomer(), ToLines()] };

        var result = QueryTranslator.Translate(query, Sources, QueryDialect.LiteDb);

        Assert.Equal("SELECT $ FROM Orders\nSELECT $ FROM Customers\nSELECT $ FROM Lines", result.Text);
        Assert.Equal([("Order", "Orders"), ("Customer", "Customers"), ("Line", "Lines")], result.Joined!.Reads.Select(r => (r.Source, r.Collection)));
        Assert.Same(query, result.Joined.Query);
        Assert.Contains("in memory", Assert.Single(result.Warnings));
        Assert.Null(result.Command);
        // Without joins, LiteDB queries are as before.
        Assert.Null(QueryTranslator.Translate(new QueryModel { Source = "Order" }, Sources, QueryDialect.LiteDb).Joined);
    }

    /// <summary>Records in memory, each a lookup of a stored name's value, as a runner reads them.</summary>
    private static Func<string, object?> Record(params (string Key, object? Value)[] values)
    {
        var map = values.ToDictionary(v => v.Key, v => v.Value);
        return name => map.GetValueOrDefault(name);
    }

    private static IEnumerable<Func<string, object?>> Shop(string source) => source switch
    {
        // Keys as a runner reads them: hex text.
        "Order" =>
        [
            Record(("Id", "o1"), ("Number", "A-1"), ("Total", 30.5m), ("CustomerId", "c1")),
            Record(("Id", "o2"), ("Number", "A-2"), ("Total", 4m), ("CustomerId", "c1")),
            Record(("Id", "o3"), ("Number", "B-1"), ("Total", 9m), ("CustomerId", "c2")),
            Record(("Id", "o4"), ("Number", "X-1"), ("Total", 1m), ("CustomerId", null))
        ],
        "Customer" =>
        [
            Record(("Id", "c1"), ("CustomerName", "Ada"), ("Region", "North"), ("Number", 7L)),
            Record(("Id", "c2"), ("CustomerName", "Bo"), ("Region", null), ("Number", 8L))
        ],
        "Line" =>
        [
            Record(("Id", "l1"), ("Product", "Lamp"), ("Quantity", 2L), ("OrderId", "o1")),
            Record(("Id", "l2"), ("Product", "Chair"), ("Quantity", 1L), ("OrderId", "o1")),
            Record(("Id", "l3"), ("Product", "Desk"), ("Quantity", 5L), ("OrderId", "o3"))
        ],
        // Codes as decimals that equal the customers' whole numbers (7.0 = 7); one has no owner.
        "Account" => [Record(("Id", "a1"), ("Code", 7.0m), ("Owner", "Ada")), Record(("Id", "a2"), ("Code", 8.00m), ("Owner", null))],
        _ => []
    };

    private static List<string> Rows(MemoryQueryResult result)
        => [.. result.Rows.Select(r => string.Join("|", r.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture))))];

    [Fact]
    public void In_memory_a_left_join_keeps_rows_and_an_inner_join_drops_them()
    {
        var left = MemoryQuery.Run(new QueryModel
        {
            Source = "Order",
            Joins = [ToCustomer(JoinKind.Left)],
            Columns = ["Number", "Customer.Name"],
            Sort = [new QuerySort("Number")]
        }, Sources, Shop);
        Assert.Equal(["A-1|Ada", "A-2|Ada", "B-1|Bo", "X-1|"], Rows(left));
        Assert.Equal(4, left.Total);
        Assert.Equal(["Number", "Customer.Name"], left.Columns.Select(c => c.Name));

        var inner = MemoryQuery.Run(new QueryModel { Source = "Order", Joins = [ToCustomer()], Columns = ["Number"], Sort = [new QuerySort("Number")] }, Sources, Shop);
        Assert.Equal(["A-1", "A-2", "B-1"], Rows(inner));
    }

    /// <summary>Order › Lines, joining only lines of more than one (the join's own condition, by either name).</summary>
    private static QueryJoin ToBigLines(JoinKind kind) => new()
    {
        Name = "Lines",
        Source = "Line",
        Kind = kind,
        On = [new JoinMatch("Id", "OrderId")],
        Where = new FilterGroup
        {
            Logic = FilterLogic.Or,
            Children =
            [
                new FilterCondition { Field = "Quantity", Operator = FilterOperator.GreaterThan, Value = "1" },
                new FilterCondition { Field = "Lines.Product", Operator = FilterOperator.Equals, Value = "Desk" }
            ]
        }
    };

    [Theory]
    [InlineData(QueryDialect.PostgreSql, "LEFT JOIN \"Lines\" AS \"Lines\" ON \"Order\".\"Id\" = \"Lines\".\"OrderId\" AND (\"Lines\".\"Quantity\" > 1 OR \"Lines\".\"Product\" = 'Desk')")]
    [InlineData(QueryDialect.SqlServer, "LEFT JOIN [Lines] AS [Lines] ON [Order].[Id] = [Lines].[OrderId] AND ([Lines].[Quantity] > 1 OR [Lines].[Product] = 'Desk')")]
    [InlineData(QueryDialect.MySql, "LEFT JOIN `Lines` AS `Lines` ON `Order`.`Id` = `Lines`.`OrderId` AND (`Lines`.`Quantity` > 1 OR `Lines`.`Product` = 'Desk')")]
    [InlineData(QueryDialect.Sqlite, "LEFT JOIN \"Lines\" AS \"Lines\" ON \"Order\".\"Id\" = \"Lines\".\"OrderId\" AND (\"Lines\".\"Quantity\" > 1 OR \"Lines\".\"Product\" = 'Desk')")]
    public void A_joins_own_condition_is_in_its_on(QueryDialect dialect, string join)
    {
        var query = new QueryModel
        {
            Source = "Order",
            Joins = [ToBigLines(JoinKind.Left)],
            Columns = ["Number", "Lines.Product"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Number", Operator = FilterOperator.StartsWith, Value = "A" }] }
        };

        var result = QueryTranslator.Translate(query, Sources, dialect);

        Assert.Contains(join, result.Text);
        // Its values are parameters beside the filter's, in the select and the count alike.
        Assert.Equal(3, result.Command!.Parameters.Count);
        Assert.Contains("@p0", result.Command.Select);
        Assert.Contains("@p2", result.Command.Count);
        Assert.Equal(result.Command.Parameters.Count, result.Command.Parameters.Select(p => p.Name).Distinct().Count());
    }

    [Fact]
    public void A_joins_own_condition_names_only_its_own_fields()
    {
        var join = ToCustomer();
        join.Where = new FilterGroup { Children = [new FilterCondition { Field = "Total", Operator = FilterOperator.GreaterThan, Value = "5" }] };
        var refused = Assert.Throws<QueryException>(() => QueryTranslator.Translate(new QueryModel { Source = "Order", Joins = [join] }, Sources, QueryDialect.Sqlite));
        Assert.Contains("only Customer's own fields", refused.Message, StringComparison.Ordinal);
        // An empty condition joins every match.
        join.Where = new FilterGroup();
        Assert.DoesNotContain("AND (", QueryTranslator.Translate(new QueryModel { Source = "Order", Joins = [join] }, Sources, QueryDialect.Sqlite).Text);
    }

    [Fact]
    public void MongoDb_puts_a_joins_own_condition_in_its_lookup()
    {
        var command = System.Text.Json.Nodes.JsonNode.Parse(QueryTranslator.Translate(new QueryModel { Source = "Order", Joins = [ToBigLines(JoinKind.Left)] },
            Sources, QueryDialect.MongoDb).Text)!;
        var lookup = command["pipeline"]![0]!["$lookup"]!["pipeline"]!.AsArray();
        Assert.Equal(2, lookup.Count);
        Assert.Equal("""{"$or":[{"Quantity":{"$gt":1}},{"Product":"Desk"}]}""", lookup[1]!["$match"]!.ToJsonString());
    }

    [Fact]
    public void In_memory_a_joins_own_condition_keeps_rows_without_its_matches()
    {
        Assert.Equal(["A-1|Lamp", "A-2|", "B-1|Desk", "X-1|"], Rows(MemoryQuery.Run(new QueryModel
        {
            Source = "Order",
            Joins = [ToBigLines(JoinKind.Left)],
            Columns = ["Number", "Lines.Product"],
            Sort = [new QuerySort("Number")]
        }, Sources, Shop)));
        // An inner join drops them, as an inner join does.
        Assert.Equal(["A-1|Lamp", "B-1|Desk"], Rows(MemoryQuery.Run(new QueryModel
        {
            Source = "Order",
            Joins = [ToBigLines(JoinKind.Inner)],
            Columns = ["Number", "Lines.Product"],
            Sort = [new QuerySort("Number")]
        }, Sources, Shop)));
    }

    [Fact]
    public void In_memory_joins_multiply_chain_filter_sort_and_page()
    {
        // Each order's lines (the many side), then each line's order's customer through the order: a chain.
        var result = MemoryQuery.Run(new QueryModel
        {
            Source = "Order",
            Joins = [ToLines(), ToCustomer()],
            Columns = ["Number", "Lines.Product", "Customer.Name"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Lines.Quantity", Operator = FilterOperator.GreaterThan, Value = "1" }] },
            Sort = [new QuerySort("Lines.Quantity", Descending: true)],
            Take = 1
        }, Sources, Shop);

        Assert.Equal(["B-1|Desk|Bo"], Rows(result));
        Assert.Equal(2, result.Total);

        var chained = MemoryQuery.Run(new QueryModel
        {
            Source = "Line",
            Joins =
            [
                new QueryJoin { Name = "Order", Source = "Order", On = [new JoinMatch("OrderId", "Id")] },
                new QueryJoin { Name = "Customer", Source = "Customer", From = "Order", On = [new JoinMatch("CustomerId", "Id")] }
            ],
            Columns = ["Product", "Customer.Name"],
            Sort = [new QuerySort("Product")]
        }, Sources, Shop);
        Assert.Equal(["Chair|Ada", "Desk|Bo", "Lamp|Ada"], Rows(chained));
    }

    [Fact]
    public void In_memory_numbers_match_by_value_and_empty_values_never_match()
    {
        var result = MemoryQuery.Run(new QueryModel
        {
            Source = "Customer",
            Joins = [new QueryJoin { Name = "Account", Source = "Account", Kind = JoinKind.Left, On = [new JoinMatch("Number", "Code")] }],
            Columns = ["Name", "Account.Id"],
            Sort = [new QuerySort("Name")]
        }, Sources, Shop);
        Assert.Equal(["Ada|a1", "Bo|a2"], Rows(result));

        // Bo's region is empty, and so is a2's owner: they don't match each other.
        var empty = MemoryQuery.Run(new QueryModel
        {
            Source = "Customer",
            Joins = [new QueryJoin { Name = "Account", Source = "Account", Kind = JoinKind.Left, On = [new JoinMatch("Region", "Owner")] }],
            Columns = ["Name", "Account.Id"],
            Sort = [new QuerySort("Name")]
        }, Sources, Shop);
        Assert.Equal(["Ada|", "Bo|"], Rows(empty));
    }

    [Fact]
    public void In_memory_joined_rows_group_and_total()
    {
        var result = MemoryQuery.Run(new QueryModel
        {
            Source = "Order",
            Joins = [ToCustomer(), ToLines(JoinKind.Left)],
            GroupBy = [new QueryGroup("Customer.Name")],
            Aggregates = [new QueryAggregate(AggregateFunction.Sum, "Lines.Quantity"), new QueryAggregate(AggregateFunction.Count, Name: "Rows")],
            Sort = [new QuerySort("Customer.Name")]
        }, Sources, Shop);

        Assert.Equal(["Ada|3|3", "Bo|5|1"], Rows(result));
        Assert.Equal(["Customer.Name", "Sum of Lines.Quantity", "Rows"], result.Columns.Select(c => c.Name));
    }

    [Fact]
    public void Linq_and_memory_queries_refuse_joins()
    {
        // A join of the source to itself is the only one a single source can name.
        var query = new QueryModel { Source = "Order", Joins = [new() { Name = "Same", Source = "Order", On = [new("Id", "Id")] }] };

        Assert.Throws<QueryException>(() => LinqTranslator.Apply(Array.Empty<object>().AsQueryable(), query, Order));
        Assert.Throws<QueryException>(() => MemoryQuery.Run(query, Order, []));
    }

    [Fact]
    public void Joins_round_trip_as_json()
    {
        var query = new QueryModel { Source = "Order", Joins = [ToCustomer(JoinKind.Left)] };

        var json = System.Text.Json.JsonSerializer.Serialize(query, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Contains("\"joins\":[{\"name\":\"Customer\",\"source\":\"Customer\",\"from\":null,\"kind\":\"Left\",\"relation\":\"Customer\",\"on\":[{\"from\":\"CustomerId\",\"to\":\"Id\"}]}]", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<QueryModel>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal(JoinKind.Left, back.Joins[0].Kind);
        Assert.Equal(new JoinMatch("CustomerId", "Id"), back.Joins[0].On[0]);
    }
}
