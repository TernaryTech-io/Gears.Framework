# Query model

Gears.Framework's query model: one that doesn't depend on any database, and translators that write it in each
database's own language. It uses no database drivers: callers run what it writes. The Gears Studio's filter builder uses it.

```csharp
var product = new QuerySource("Product", "Product",
[
    new QueryField("Id", "Id", QueryFieldType.Key, Nullable: false),
    new QueryField("Name", "Name", QueryFieldType.Text),
    new QueryField("Price", "Price", QueryFieldType.Decimal)
]);

var query = new QueryModel
{
    Source = "Product",
    Filter = new FilterGroup
    {
        Logic = FilterLogic.Or,
        Children =
        [
            new FilterCondition { Field = "Price", Operator = FilterOperator.LessThan, Value = "5" },
            new FilterCondition { Field = "Name", Operator = FilterOperator.Contains, Value = "tea" }
        ]
    },
    Sort = [new QuerySort("Price", Descending: true)],
    Take = 25
};

var sql = QueryTranslator.Translate(query, product, QueryDialect.PostgreSql);
// sql.Text:    SELECT "Id", "Name", "Price" FROM "Product" WHERE "Price" < 5 OR "Name" ILIKE '%tea%' ESCAPE '!' ...
// sql.Command: the same with @p0, @p1 parameters, plus a COUNT(*) for the total.
```

- **Sources and fields:**
  - Fields have a name, which queries use, and a stored name, the column or document field. A
    rename that pins the stored name doesn't break queries.
  - The field type decides which operators apply (`QueryValues.OperatorsFor`) and how values are
    parsed. Values are invariant text: `19.99`, `true`, `2026-10-28T14:30`, and keys as 24 hex
    digits.
- **Filters:** groups (`And`/`Or`) of conditions and nested groups. In JSON a node's kind comes
  first: `{"kind": "group", ...}` or `{"kind": "condition", ...}`.
- **Joins:** `Joins` brings in other sources, each by a name, matching pairs of equal fields
  (`On`) of compatible types (the same type, or two numbers). A join keeps only matching rows
  (`Inner`) or every row (`Left`), and attaches to the main source or to an earlier join (`From`),
  so joins chain and a source can be joined more than once. Its fields are named
  `{Join}.{Field}` everywhere, result columns included; a name without a dot is the main
  source's. `Relation` is for the caller (Gears works `On` out from a relationship's name); the
  translators read only `On`. Pass every source to `Translate(query, sources, dialect)`.

  A join can also have its own condition, `Where`, on the joined rows: only rows that match it
  are joined. It names only the join's own fields, by the source's name (`Quantity`) or the
  query's (`Lines.Quantity`). With a left join, a row whose matches all fail it is kept without
  them, where the query's `Filter` would leave the row out. In SQL it's in the join's `ON`, in
  MongoDB a second `$match` in its `$lookup`, and in memory the joined records are filtered
  first.

  ```csharp
  var query = new QueryModel
  {
      Source = "Order",
      Joins = [new QueryJoin { Name = "Customer", Source = "Customer", Kind = JoinKind.Left, On = [new JoinMatch("CustomerId", "Id")] }],
      Columns = ["Number", "Customer.Name"]
  };
  QueryTranslator.Translate(query, [order, customer], QueryDialect.PostgreSql);
  // SELECT "Order"."Number", "Customer"."Name" AS "Customer.Name" FROM "Order" AS "Order"
  // LEFT JOIN "Customer" AS "Customer" ON "Order"."CustomerId" = "Customer"."Id"
  ```

  How each dialect joins:
  - **SQL:** `INNER JOIN` / `LEFT JOIN … ON …`, each table aliased by its name in the query.
  - **MongoDB:** an `aggregate`: per join a `$lookup` (its pairs in `$expr`, an empty value never
    matching) into `__{Join}`, then an `$unwind` keeping rows without a match for a left join. The
    filter comes first when it names only the main source's fields. The result's columns are
    `c0`, `c1`… (`TranslatedQuery.Columns` gives each's alias as its stored name), since a dot in a
    field name is a path to MongoDB.
  - **Cosmos and LiteDB** can't join: `TranslatedQuery.Joined` lists the collections/containers
    to read whole, and the
    runner runs the query over their records with `MemoryQuery.Run(query, sources, records)`,
    which joins (numbers matching by value, an empty value never matching), filters, sorts and
    pages, or groups and totals.
  - `LinqTranslator` and the one-source `MemoryQuery.Run` refuse joins.
- **Dialects:** values are written the way Gears.Framework and EF Core store them.

  | Dialect | Output | Storage details |
  |---|---|---|
  | `PostgreSql` | Parameterized SQL | Keys as hex text, dates in UTC, `ILIKE`. |
  | `SqlServer` | Parameterized SQL | Keys as bytes. Paging uses `OFFSET … FETCH`. |
  | `MySql` | Parameterized SQL | Keys as bytes. |
  | `Sqlite` | Parameterized SQL | Keys as bytes. Decimals, dates and GUIDs are stored as text, so decimals are compared as `CAST(… AS REAL)`. |
  | `Snowflake` | Parameterized SQL with `:p0` parameters (the Snowflake connector doesn't bind `@p0`) | Keys as `BINARY(12)` (`TO_BINARY('…', 'HEX')` in display text), native `NUMBER` values, `ILIKE`, and `LIMIT … OFFSET` paging (`LIMIT NULL` when only skipping). Dates are `TIMESTAMP_NTZ` as EF writes them, so date groups use `TO_CHAR` without a time zone conversion. |
  | `Cosmos` | Cosmos SQL for `QueryDefinition` | Keys as hex strings in `id`; `CONTAINS`/`STARTSWITH` with case-insensitive matching, `OFFSET … LIMIT`, and in-memory container joins. |
  | `DuckDb` | Parameterized DuckDB SQL | BLOB keys, `$p0` parameters, UUID literals, `ILIKE`, `strftime` date groups and `LIMIT … OFFSET`. |
  | `MongoDb` | A `find` command in Extended JSON (`MongoFindSpec` for the driver) | Keys are ObjectIds in `_id`, decimals are Decimal128, GUIDs are standard UUIDs. |
  | `LiteDb` | Its SQL-like language, with parameters in a `BsonDocument` | Keys are ObjectIds in `_id`. Sorts by one field; extra keys give a warning. |
- **Text matching** ignores case in every dialect.
- **Errors:** a query that doesn't fit its source throws `QueryException` with a message to show
  users.
