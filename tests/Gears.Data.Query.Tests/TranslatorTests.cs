using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gears.Data.Query.Tests;

public class TranslatorTests
{
    // Name is stored under another column, as after a rename that pinned the stored name.
    private static readonly QuerySource Product = new("Product", "Product",
    [
        new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
        new QueryField("Name", "ProductName", QueryFieldType.Text, Nullable: false),
        new QueryField("Price", "Price", QueryFieldType.Decimal, Nullable: false),
        new QueryField("InStock", "InStock", QueryFieldType.Boolean),
        new QueryField("Added", "Added", QueryFieldType.DateTime)
    ]);

    /// <summary>Price over 10, and a name containing "a%b" or starting with "x"; newest first, then by name.</summary>
    private static QueryModel Nested() => new()
    {
        Source = "Product",
        Columns = ["Name", "Price"],
        Filter = new FilterGroup
        {
            Logic = FilterLogic.And,
            Children =
            [
                new FilterCondition { Field = "Price", Operator = FilterOperator.GreaterThan, Value = "10" },
                new FilterGroup
                {
                    Logic = FilterLogic.Or,
                    Children =
                    [
                        new FilterCondition { Field = "Name", Operator = FilterOperator.Contains, Value = "a%b" },
                        new FilterCondition { Field = "Name", Operator = FilterOperator.StartsWith, Value = "x" }
                    ]
                }
            ]
        },
        Sort = [new QuerySort("Price", Descending: true), new QuerySort("Name")],
        Skip = 40,
        Take = 20
    };

    [Theory]
    [InlineData(QueryDialect.SqlServer, "FROM [crm].[Customer]")]
    [InlineData(QueryDialect.PostgreSql, "FROM \"crm\".\"Customer\"")]
    [InlineData(QueryDialect.MySql, "FROM `crm`.`Customer`")]
    [InlineData(QueryDialect.Snowflake, "FROM \"crm\".\"Customer\"")]
    [InlineData(QueryDialect.DuckDb, "FROM \"crm\".\"Customer\"")]
    public void A_schema_qualifies_the_table(QueryDialect dialect, string from)
    {
        var source = Product with { StoredName = "Customer", Schema = "crm" };
        var text = QueryTranslator.Translate(new QueryModel { Source = "Product", Take = 5 }, source, dialect).Text;
        Assert.Contains(from, text);
    }

    [Fact]
    public void Sqlite_casts_decimals_and_escapes_like()
    {
        var result = QueryTranslator.Translate(Nested(), Product, QueryDialect.Sqlite);

        Assert.Equal(
            """
            SELECT "ProductName" AS "Name", "Price"
            FROM "Product"
            WHERE CAST("Price" AS REAL) > 10 AND ("ProductName" LIKE '%a!%b%' ESCAPE '!' OR "ProductName" LIKE 'x%' ESCAPE '!')
            ORDER BY CAST("Price" AS REAL) DESC, "ProductName"
            LIMIT 20 OFFSET 40
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal("sql", result.Language);
        Assert.Equal(["Name", "Price"], result.Columns.Select(c => c.Name));

        var command = result.Command!;
        Assert.Contains("CAST(\"Price\" AS REAL) > @p0 AND (\"ProductName\" LIKE @p1 ESCAPE '!' OR \"ProductName\" LIKE @p2 ESCAPE '!')", command.Select);
        Assert.Equal("SELECT COUNT(*) FROM \"Product\" WHERE CAST(\"Price\" AS REAL) > @p0 AND (\"ProductName\" LIKE @p1 ESCAPE '!' OR \"ProductName\" LIKE @p2 ESCAPE '!')", command.Count);
        // SQLite compares the text-stored decimal as REAL, so the parameter is a double.
        Assert.Equal([10.0, "%a!%b%", "x%"], command.Parameters.Select(p => p.Value));
    }

    [Fact]
    public void PostgreSql_uses_ilike_hex_keys_and_utc_dates()
    {
        var query = new QueryModel
        {
            Source = "Product",
            Filter = new FilterGroup
            {
                Logic = FilterLogic.Or,
                Children =
                [
                    new FilterCondition { Field = "Id", Operator = FilterOperator.In, Values = ["0102030405060708090a0b0c", "0c0b0a090807060504030201"] },
                    new FilterCondition { Field = "Name", Operator = FilterOperator.NotContains, Value = "o'k" },
                    new FilterCondition { Field = "Added", Operator = FilterOperator.Between, Values = ["2026-01-01T00:00:00", "2026-12-31T23:59:59"] },
                    new FilterCondition { Field = "InStock", Operator = FilterOperator.Equals, Value = "true" }
                ]
            },
            Take = 50
        };

        var result = QueryTranslator.Translate(query, Product, QueryDialect.PostgreSql);

        Assert.Equal(
            """
            SELECT "Id", "ProductName" AS "Name", "Price", "InStock", "Added"
            FROM "Product"
            WHERE "Id" IN ('0102030405060708090a0b0c', '0c0b0a090807060504030201') OR "ProductName" NOT ILIKE '%o''k%' ESCAPE '!' OR "Added" BETWEEN '2026-01-01 00:00:00Z' AND '2026-12-31 23:59:59Z' OR "InStock" = TRUE
            LIMIT 50
            """.ReplaceLineEndings("\n"), result.Text);
        var added = Assert.IsType<DateTime>(result.Command!.Parameters[3].Value);
        Assert.Equal(DateTimeKind.Utc, added.Kind);
    }

    [Fact]
    public void SqlServer_pages_with_offset_fetch_even_without_a_sort()
    {
        var query = new QueryModel
        {
            Source = "Product",
            Columns = ["Id", "Name"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Id", Operator = FilterOperator.Equals, Value = "0102030405060708090A0B0C" }] },
            Skip = 10,
            Take = 5
        };

        var result = QueryTranslator.Translate(query, Product, QueryDialect.SqlServer);

        Assert.Equal(
            """
            SELECT [Id], [ProductName] AS [Name]
            FROM [Product]
            WHERE [Id] = 0x0102030405060708090A0B0C
            ORDER BY (SELECT NULL)
            OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(Convert.FromHexString("0102030405060708090A0B0C"), result.Command!.Parameters[0].Value);
    }

    [Fact]
    public void Snowflake_uses_ilike_binary_keys_and_limit_offset()
    {
        var query = new QueryModel
        {
            Source = "Product",
            Columns = ["Id", "Name"],
            Filter = new FilterGroup
            {
                Children =
                [
                    new FilterCondition { Field = "Id", Operator = FilterOperator.Equals, Value = "0102030405060708090A0B0C" },
                    new FilterCondition { Field = "Name", Operator = FilterOperator.Contains, Value = "o'k" }
                ]
            },
            Skip = 10,
            Take = 5
        };

        var result = QueryTranslator.Translate(query, Product, QueryDialect.Snowflake);

        Assert.Equal(
            """
            SELECT "Id", "ProductName" AS "Name"
            FROM "Product"
            WHERE "Id" = TO_BINARY('0102030405060708090A0B0C', 'HEX') AND "ProductName" ILIKE '%o''k%' ESCAPE '!'
            LIMIT 5 OFFSET 10
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(Convert.FromHexString("0102030405060708090A0B0C"), result.Command!.Parameters[0].Value);
        // The Snowflake connector binds :name, not @name.
        Assert.Contains("\"Id\" = :p0 AND \"ProductName\" ILIKE :p1", result.Command.Select);
        Assert.DoesNotContain("@p", result.Command.Select + result.Command.Count);
    }

    [Fact]
    public void DuckDb_uses_dollar_parameters_and_native_blob_uuid_literals()
    {
        var source = new QuerySource(
            "Order",
            "Order",
            [
                new QueryField("Id", "Id", QueryFieldType.Key),
                new QueryField("Ref", "Ref", QueryFieldType.Guid),
                new QueryField("Name", "Name", QueryFieldType.Text)
            ]);
        var query = new QueryModel
        {
            Source = "Order",
            Columns = ["Id", "Ref"],
            Filter = new FilterGroup
            {
                Children =
                [
                    new FilterCondition
                    {
                        Field = "Id",
                        Operator = FilterOperator.Equals,
                        Value = "0102030405060708090A0B0C"
                    },
                    new FilterCondition
                    {
                        Field = "Ref",
                        Operator = FilterOperator.Equals,
                        Value = "00112233-4455-6677-8899-aabbccddeeff"
                    },
                    new FilterCondition
                    {
                        Field = "Name",
                        Operator = FilterOperator.Contains,
                        Value = "Ada"
                    }
                ]
            },
            Skip = 5,
            Take = 10
        };

        var result = QueryTranslator.Translate(query, source, QueryDialect.DuckDb);

        Assert.Equal(
            """
            SELECT "Id", "Ref"
            FROM "Order"
            WHERE "Id" = from_hex('0102030405060708090A0B0C') AND "Ref" = '00112233-4455-6677-8899-aabbccddeeff'::UUID AND "Name" ILIKE '%Ada%' ESCAPE '!'
            LIMIT 10 OFFSET 5
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Contains("\"Id\" = $p0", result.Command!.Select);
        Assert.Equal(Convert.FromHexString("0102030405060708090A0B0C"), result.Command.Parameters[0].Value);
        Assert.IsType<Guid>(result.Command.Parameters[1].Value);
    }

    [Fact]
    public void Snowflake_skips_without_a_take_through_limit_null()
    {
        var result = QueryTranslator.Translate(new QueryModel { Source = "Product", Columns = ["Name"], Skip = 10 }, Product, QueryDialect.Snowflake);

        Assert.EndsWith("LIMIT NULL OFFSET 10", result.Text);
    }

    [Fact]
    public void DuckDb_skips_without_a_take_through_offset_alone()
    {
        var result = QueryTranslator.Translate(new QueryModel { Source = "Product", Columns = ["Name"], Skip = 10 }, Product, QueryDialect.DuckDb);

        Assert.EndsWith("\nOFFSET 10", result.Text);
        Assert.DoesNotContain("LIMIT", result.Text);
    }

    [Fact]
    public void MySql_quotes_with_backticks_and_needs_a_limit_before_offset()
    {
        var query = new QueryModel
        {
            Source = "Product",
            Columns = ["Name"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Name", Operator = FilterOperator.IsEmpty }] },
            Skip = 5
        };

        var result = QueryTranslator.Translate(query, Product, QueryDialect.MySql);

        Assert.Equal(
            """
            SELECT `ProductName` AS `Name`
            FROM `Product`
            WHERE (`ProductName` IS NULL OR `ProductName` = '')
            LIMIT 18446744073709551615 OFFSET 5
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Empty(result.Command!.Parameters);
    }

    [Fact]
    public void MongoDb_writes_a_find_command()
    {
        var result = QueryTranslator.Translate(Nested(), Product with { Fields = [.. Product.Fields.Select(f => f.Name == "Id" ? f with { StoredName = "_id" } : f)] }, QueryDialect.MongoDb);

        Assert.Equal("json", result.Language);
        var command = JsonNode.Parse(result.Text)!.AsObject();
        Assert.Equal("Product", (string?)command["find"]);
        Assert.Equal(
            """{"$and":[{"Price":{"$gt":{"$numberDecimal":"10"}}},{"$or":[{"ProductName":{"$regex":"a%b","$options":"i"}},{"ProductName":{"$regex":"^x","$options":"i"}}]}]}""",
            command["filter"]!.ToJsonString());
        Assert.Equal("""{"ProductName":1,"Price":1,"_id":0}""", command["projection"]!.ToJsonString());
        Assert.Equal("""{"Price":-1,"ProductName":1}""", command["sort"]!.ToJsonString());
        Assert.Equal(40, (int?)command["skip"]);
        Assert.Equal(20, (int?)command["limit"]);

        var find = result.Mongo!;
        Assert.Equal(command["filter"]!.ToJsonString(), find.Filter);
        Assert.Equal((40, 20), (find.Skip, find.Limit));
    }

    [Fact]
    public void Cosmos_writes_container_sql_with_hex_keys_and_in_memory_join_metadata()
    {
        var result = QueryTranslator.Translate(Nested(), Product, QueryDialect.Cosmos);

        Assert.Equal("sql", result.Language);
        Assert.Equal(
            """
            SELECT c.ProductName AS Name, c.Price
            FROM c
            WHERE c.Price > 10 AND (CONTAINS(c.ProductName, "a%b", true) OR STARTSWITH(c.ProductName, "x", true))
            ORDER BY c.Price DESC, c.ProductName
            OFFSET 40 LIMIT 20
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal("c.Price > @p0 AND (CONTAINS(c.ProductName, @p1, true) OR STARTSWITH(c.ProductName, @p2, true))",
            result.Command!.Select.Split("WHERE ", StringSplitOptions.None)[1].Split(" ORDER BY", StringSplitOptions.None)[0]);
        Assert.Equal(["a%b"], result.Command.Parameters.Where(p => p.Value is string).Select(p => (string)p.Value!).Take(1));
        Assert.Single(result.Warnings);

        var keyQuery = new QueryModel
        {
            Source = "Product",
            Filter = new FilterGroup
            {
                Children =
                [
                    new FilterCondition
                    {
                        Field = "Id",
                        Operator = FilterOperator.Equals,
                        Value = "0102030405060708090A0B0C"
                    }
                ]
            }
        };
        var key = QueryTranslator.Translate(keyQuery, Product, QueryDialect.Cosmos);
        Assert.Equal("0102030405060708090a0b0c", key.Command!.Parameters[0].Value);
        Assert.Contains("c.Id = \"0102030405060708090a0b0c\"", key.Text);
    }

    [Fact]
    public void Cosmos_writes_every_operator_odd_names_and_stored_value_formats()
    {
        var source = new QuerySource("Visit", "visits",
        [
            new QueryField("Name", "full name", QueryFieldType.Text),
            new QueryField("Count", "Count", QueryFieldType.Integer),
            new QueryField("Ref", "Ref", QueryFieldType.Guid),
            new QueryField("Added", "Added", QueryFieldType.DateTime),
            new QueryField("At", "At", QueryFieldType.Time),
            new QueryField("On", "On", QueryFieldType.Date)
        ]);
        var query = new QueryModel
        {
            Source = "Visit",
            Columns = ["Count"],
            Filter = new FilterGroup
            {
                Children =
                [
                    new FilterCondition { Field = "Name", Operator = FilterOperator.EndsWith, Value = "z" },
                    new FilterCondition { Field = "Name", Operator = FilterOperator.NotContains, Value = "q" },
                    new FilterCondition { Field = "Count", Operator = FilterOperator.In, Values = ["1", "2"] },
                    new FilterCondition { Field = "Count", Operator = FilterOperator.NotIn, Values = ["3"] },
                    new FilterCondition { Field = "Ref", Operator = FilterOperator.Equals, Value = "6F9619FF-8B86-D011-B42D-00C04FC964FF" },
                    // Without a kind, a date and time is UTC, written at a fixed width as stored.
                    new FilterCondition { Field = "Added", Operator = FilterOperator.Between, Values = ["2026-11-26T10:00:00", "2026-11-26T12:00:00+02:00"] },
                    new FilterCondition { Field = "At", Operator = FilterOperator.GreaterThan, Value = "09:30" },
                    new FilterCondition { Field = "On", Operator = FilterOperator.LessThanOrEqual, Value = "2026-11-26" },
                    new FilterCondition { Field = "Name", Operator = FilterOperator.IsEmpty }
                ]
            },
            Skip = 5
        };

        var result = QueryTranslator.Translate(query, source, QueryDialect.Cosmos);

        Assert.Equal(
            """
            SELECT c.Count
            FROM c
            WHERE ENDSWITH(c["full name"], "z", true) AND NOT CONTAINS(c["full name"], "q", true) AND c.Count IN (1, 2) AND c.Count NOT IN (3) AND c.Ref = "6f9619ff-8b86-d011-b42d-00c04fc964ff" AND c.Added BETWEEN "2026-11-26T10:00:00.0000000Z" AND "2026-11-26T10:00:00.0000000Z" AND c.At > "09:30:00.0000000" AND c.On <= "2026-11-26" AND (NOT IS_DEFINED(c["full name"]) OR c["full name"] = null OR c["full name"] = "")
            OFFSET 5 LIMIT 2147483647
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Equal(
            "SELECT VALUE COUNT(1) FROM c WHERE ENDSWITH(c[\"full name\"], @p0, true) AND NOT CONTAINS(c[\"full name\"], @p1, true) AND c.Count IN (@p2, @p3) AND c.Count NOT IN (@p4) AND c.Ref = @p5 AND c.Added BETWEEN @p6 AND @p7 AND c.At > @p8 AND c.On <= @p9 AND (NOT IS_DEFINED(c[\"full name\"]) OR c[\"full name\"] = null OR c[\"full name\"] = \"\")",
            result.Command!.Count);
        Assert.Equal("2026-11-26T10:00:00.0000000Z", result.Command.Parameters[6].Value);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void Cosmos_joins_are_deferred_to_memory()
    {
        var order = Product with { Name = "Order", StoredName = "orders" };
        var result = QueryTranslator.Translate(
            new QueryModel
            {
                Source = "Product",
                Joins =
                [
                    new QueryJoin
                    {
                        Name = "Order",
                        Source = "Order",
                        On = [new JoinMatch("Id", "Id")]
                    }
                ]
            },
            [Product, order],
            QueryDialect.Cosmos);

        Assert.NotNull(result.Joined);
        Assert.Equal(["Product", "orders"], result.Joined.Reads.Select(read => read.Collection));
        Assert.Contains("doesn't join", result.Warnings[0]);
    }

    [Fact]
    public void MongoDb_writes_keys_as_object_ids_and_guids_as_uuids()
    {
        var source = new QuerySource("Order", "Order", [new QueryField("Id", "_id", QueryFieldType.Key), new QueryField("Ref", "Ref", QueryFieldType.Guid)]);
        var query = new QueryModel
        {
            Source = "Order",
            Filter = new FilterGroup
            {
                Children =
                [
                    new FilterCondition { Field = "Id", Operator = FilterOperator.Equals, Value = "0102030405060708090a0b0c" },
                    new FilterCondition { Field = "Ref", Operator = FilterOperator.NotEquals, Value = "00112233-4455-6677-8899-aabbccddeeff" }
                ]
            }
        };

        var result = QueryTranslator.Translate(query, source, QueryDialect.MongoDb);

        Assert.Equal(
            """{"$and":[{"_id":{"$oid":"0102030405060708090a0b0c"}},{"Ref":{"$ne":{"$binary":{"base64":"ABEiM0RVZneImaq7zN3u/w==","subType":"04"}}}}]}""",
            result.Mongo!.Filter);
        // Every field is returned, so there's no projection.
        Assert.Null(result.Mongo.Projection);
    }

    [Fact]
    public void LiteDb_writes_its_sql_and_warns_about_extra_sort_keys()
    {
        var result = QueryTranslator.Translate(Nested(), Product, QueryDialect.LiteDb);

        Assert.Equal(
            """
            SELECT $.ProductName, $.Price
            FROM Product
            WHERE $.Price > DECIMAL('10') AND (INDEXOF(LOWER($.ProductName), 'a%b') >= 0 OR INDEXOF(LOWER($.ProductName), 'x') = 0)
            ORDER BY $.Price DESC
            LIMIT 20 OFFSET 40
            """.ReplaceLineEndings("\n"), result.Text);
        Assert.Single(result.Warnings);
        Assert.Equal("$.Price > @p0 AND (INDEXOF(LOWER($.ProductName), @p1) >= 0 OR INDEXOF(LOWER($.ProductName), @p2) = 0)", result.Command!.Where);
        Assert.Equal("$.Price DESC", result.Command.OrderBy);
        Assert.Equal([10m, "a%b", "x"], result.Command.Parameters.Select(p => p.Value));
    }

    [Theory]
    [InlineData("Colour", FilterOperator.Equals, "red", "Product has no field Colour.")]
    [InlineData("InStock", FilterOperator.Contains, "x", "InStock (true or false) can't use Contains.")]
    [InlineData("Price", FilterOperator.Equals, "cheap", "'cheap' isn't a valid number for Price.")]
    [InlineData("Id", FilterOperator.Equals, "123", "'123' isn't a valid key (24 hex digits) for Id.")]
    [InlineData("Name", FilterOperator.Contains, "", "Contains on Name needs a value.")]
    public void Invalid_conditions_are_explained(string field, FilterOperator op, string value, string message)
    {
        var query = new QueryModel { Source = "Product", Filter = new FilterGroup { Children = [new FilterCondition { Field = field, Operator = op, Value = value }] } };

        var error = Assert.Throws<QueryException>(() => QueryTranslator.Translate(query, Product, QueryDialect.Sqlite));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void Between_needs_two_values()
    {
        var query = new QueryModel { Source = "Product", Filter = new FilterGroup { Children = [new FilterCondition { Field = "Price", Operator = FilterOperator.Between, Values = ["1"] }] } };

        Assert.Equal("Between on Price needs two values.", Assert.Throws<QueryException>(() => QueryTranslator.Translate(query, Product, QueryDialect.Sqlite)).Message);
    }

    [Fact]
    public void Empty_groups_match_everything()
    {
        var query = new QueryModel { Source = "Product", Filter = new FilterGroup { Children = [new FilterGroup { Logic = FilterLogic.Or }] } };

        var result = QueryTranslator.Translate(query, Product, QueryDialect.Sqlite);

        Assert.DoesNotContain("WHERE", result.Text);
        Assert.Equal("SELECT COUNT(*) FROM \"Product\"", result.Command!.Count);
    }

    [Fact]
    public void Queries_read_from_json()
    {
        const string json = """
            {
              "source": "Product",
              "filter": { "kind": "group", "logic": "Or", "children": [
                { "kind": "condition", "field": "Price", "operator": "LessThan", "value": "5" },
                { "kind": "group", "logic": "And", "children": [
                  { "kind": "condition", "field": "Name", "operator": "In", "values": ["Tea", "Coffee"] }
                ] }
              ] },
              "sort": [{ "field": "Name", "descending": false }],
              "take": 10
            }
            """;

        var query = JsonSerializer.Deserialize<QueryModel>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var result = QueryTranslator.Translate(query, Product, QueryDialect.Sqlite);

        Assert.Contains("WHERE CAST(\"Price\" AS REAL) < 5 OR \"ProductName\" IN ('Tea', 'Coffee')", result.Text);
        Assert.Contains("ORDER BY \"ProductName\"", result.Text);
    }

    [Fact]
    public void Operators_depend_on_the_type()
    {
        Assert.Contains(FilterOperator.Contains, QueryValues.OperatorsFor(QueryFieldType.Text));
        Assert.DoesNotContain(FilterOperator.GreaterThan, QueryValues.OperatorsFor(QueryFieldType.Key));
        Assert.Contains(FilterOperator.Between, QueryValues.OperatorsFor(QueryFieldType.Date));
        Assert.Equal(4, QueryValues.OperatorsFor(QueryFieldType.Boolean).Count);
    }
}
