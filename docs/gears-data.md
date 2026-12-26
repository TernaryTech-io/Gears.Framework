# Working with data

Gears.Framework puts databases and files behind one CRUD-style API: `Fetch`, `Insert`, `Update`,
`Upsert`, `Delete` and `Find`/`AsQueryable`. You describe your records with attributes, and each
provider builds its mapping from them, so you rarely write `OnModelCreating` or mapping code.

Gears.Framework isn't a full ORM and doesn't wrap every provider-specific feature. It covers the common
operations, the same way, on every store it supports.

This guide covers, in order:

1. [Records and data access](#part-1-records-and-data-access): records, attributes, settings and the provider API.
2. [Providers](#part-2-providers): choosing a store and registering it.
3. [The REST API](#part-3-the-rest-api): exposing your records over REST.

Each provider's own README has the full detail for that package.

| Package | What it is |
| --- | --- |
| [Gears.Framework](../src/Gears.Framework) | Records, attributes, settings, file storage, EF Core base classes, text → typed value conversion, the database-independent [query model](../src/Gears.Framework/Data/Query/README.md), the REST API, and [code generation](gears-code.md), including model libraries (records, data sources, providers) from a spec |
| [Gears.Data.MsSql](../src/Providers/Gears.Data.MsSql/README.md) | SQL Server (EF Core) |
| [Gears.Data.PgSql](../src/Providers/Gears.Data.PgSql/README.md) | PostgreSQL (EF Core, Npgsql) |
| [Gears.Data.MySql](../src/Providers/Gears.Data.MySql/README.md) | MySQL (EF Core, Oracle's provider) |
| [Gears.Data.Sqlite](../src/Providers/Gears.Data.Sqlite/README.md) | SQLite (EF Core) |
| [Gears.Data.DuckDb](../src/Providers/Gears.Data.DuckDb/README.md) | DuckDB, embedded (EF Core) |
| [Gears.Data.Snowflake](../src/Providers/Gears.Data.Snowflake/README.md) | Snowflake (EF Core) |
| [Gears.Data.MongoDb](../src/Providers/Gears.Data.MongoDb/README.md) | MongoDB (EF Core) |
| [Gears.Data.Cosmos](../src/Providers/Gears.Data.Cosmos/README.md) | Azure Cosmos DB for NoSQL (EF Core) |
| [Gears.Data.LiteDb](../src/Providers/Gears.Data.LiteDb/README.md) | LiteDB, embedded documents (not EF Core) |
| [Gears.Data.Csv](../src/Providers/Gears.Data.Csv/README.md) | A CSV file, in memory (not EF Core) |
| [Gears.Data.Spreadsheet](../src/Providers/Gears.Data.Spreadsheet/README.md) | An Excel `.xlsx` workbook (not EF Core) |

Everything targets `net10.0`. The project is early and actively evolving, so APIs
may change.

---

## Part 1: Records and data access

You normally reference a provider package, which brings Gears.Framework in. Everything in this part applies to
every provider.

### How the pieces fit

| Layer | You write | Role |
| --- | --- | --- |
| **Records** | A record interface and the classes that implement it | Your data, marked up with `Db*` attributes. |
| **Data source** | A small subclass of the provider's data source base | One open connection to the store (for EF providers, a `DbContext`). Builds its model from the attributes. |
| **Provider (service)** | A small subclass of the provider's provider base | What your application injects. Each call opens a data source, does the work, saves, and disposes it. |
| **Factory** | Nothing | Creates data sources from the settings. Registered for you. |
| **Builder** | Nothing | Creates, updates and drops the physical store and its tables, and manages EF Core migrations. Registered for you. |

One record interface maps to one data source and one provider. An application can register several
record interfaces, each on any provider, such as its own SQLite database beside an existing SQL
Server one.

### Step 1: define a record interface and records

A **record interface** groups the record types that live in one store. It must extend `IRecord`.
Records implement it, usually by deriving from `RecordBase`:

```csharp
using Gears.Data;

public interface IShopRecord : IRecord { }

[DbTable("customers")]
public class Customer : RecordBase, IShopRecord
{
    [DbColumn("customer_name")]
    public string Name { get; set; } = string.Empty;

    [DbIndex(Unique = true, Name = "ux_customers_email")]
    public string Email { get; set; } = string.Empty;

    [DbHasConversion<string>]                       // store the enum as text
    public CustomerTier Tier { get; set; }

    [DbIgnore]                                      // not stored
    public string DisplayName => $"{Name} <{Email}>";

    [DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(Order.Customer))]
    public List<Order> Orders { get; set; } = [];
}

[DbTable("orders")]
public class Order : RecordBase, IShopRecord
{
    [DbIndex(GroupId = 1, Name = "ix_orders_status_placed")]   // composite index:
    public OrderStatus Status { get; set; }                     // same GroupId
    [DbIndex(GroupId = 1, Name = "ix_orders_status_placed")]
    public DateTime PlacedOn { get; set; }

    public decimal Total { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(Customer.Orders))]
    public Customer? Customer { get; set; }

    [DbOwnsOne(InverseRelation = DbRelationType.SingleSided)]    // embedded in the order
    public Address ShipTo { get; set; } = new();
}
```

> **Discovery rule:** the record interface, its record classes, its data source and its provider must
> all be in the **same assembly**. Gears.Framework finds them by scanning the interface's assembly.

Every record has three members from `IRecord`:

- **`Id`** is a `Key`: a 12-byte, MongoDB ObjectId-compatible value (`Key.NewKey()`), convertible to
  and from `byte[]` and a 24-digit hex `string`. New records get one on insert. A record whose `Id`
  you set yourself is treated as one that already exists.
- **`Version`** records who created and last updated the record, when, and a version number. It's a
  **mutable struct**, so assign it back: `record.Version = record.Version.Update();`.
- **`TimeStamp`** is the `[DbVersion]` concurrency token (a row version where the store has one).

#### The mapping attributes

| Attribute | Purpose |
| --- | --- |
| `[DbTable("name", Schema = "...")]` / `[DbCollection]` | Table or collection name, and schema. |
| `[DbColumn("name", Order = n, TypeName = "...")]` | Column name (used verbatim), order and store type. |
| `[DbIndex]` | An index. `GroupId` ≥ 0 makes composites; `Unique`, `IsDecendng`, `Name`, `FilterSql`. |
| `[DbIgnore]` | Don't store the property. |
| `[DbHasOne]` / `[DbHasMany]` | A relationship to records stored separately. `InverseRelation` (`ToOne`, `ToMany`, `SingleSided`) and `InverseProperty` describe the other side; `ForeignKey` names the key properties when conventions wouldn't find them. `[DbHasMany(StoreAsCollection = true)]` stores a list inline (net10.0). |
| `[DbOwnsOne]` / `[DbOwnsMany]` | Values owned by the record: table-split or embedded, by provider. |
| `[DbHasConversion<T>]` / `[DbHasConversion<T, TConverter>]` | Store the value as another type. |
| `[DbDefaultValue]` | A column default (relational providers). Text is converted to the property's type. |
| `[DbFormat]` | A display hint only; no effect on storage. |
| `[DbFileType]` | Makes the record type a file type, keyed by its files' catalog ids (see File storage). |

Names you give with `[DbTable]`/`[DbColumn]` are always used as written. Names derived from types
and properties follow `Naming.TableCasing`/`ColumnCasing` (`SnakeCase`, `CamelCase`, ...). EF's own
conventions still apply `[Required]`, `[MaxLength]` and `[StringLength]`.

#### Tables you don't own: `ExternalRecord`

For a table or collection that another application owns, derive from `ExternalRecord` and mark its
own key columns with `[Key]`. It has no `Version` or `TimeStamp` columns, and its `Id` wraps its key
values:

```csharp
public interface ICrmRecord : IRecord { }

[DbTable("customer", Schema = "crm")]
public class CrmCustomer : ExternalRecord, ICrmRecord
{
    [Key(Generated = KeyGeneration.Database)]
    public int CustomerId { get; set; }

    public string Name { get; set; } = string.Empty;
}

[DbTable("order_line", Schema = "crm")]
public class CrmOrderLine : ExternalRecord, ICrmRecord
{
    [Key(Order = 0)] public int OrderId { get; set; }
    [Key(Order = 1)] public int LineNo { get; set; }
}

var customer = provider.Fetch<CrmCustomer>(Key.Of(42));
var line = provider.Fetch<CrmOrderLine>(Key.Of(7, 2));     // composite key
```

Register such an interface with `UseExistingDatabase()` (below), so nothing is ever dropped. An
`ExternalRecord` with no `[Key]` property (a view) can be queried but not fetched by key or written.

### Step 2: settings

All configuration for one data source is a single `DatabaseSettings` object. Set it in code, bind it
from configuration, or store it as JSON.

```csharp
services.UseSqliteDataSource<IShopRecord>(s => s
    .UseConnection("Data Source=data/shop.db")
    .UseCasing(table: CasingOption.SnakeCase, column: CasingOption.SnakeCase));
```

```json
{
  "TernaryData": {
    "DataSources": {
      "Shop": {
        "Provider": "Sqlite",
        "ConnectionString": "Data Source=data/shop.db",
        "Naming": { "TableCasing": "SnakeCase", "ColumnCasing": "SnakeCase" }
      }
    }
  }
}
```

```csharp
services.UseSqliteDataSource<IShopRecord>(builder.Configuration, "Shop");
```

| Group | Settings |
| --- | --- |
| Connection | `ConnectionString`, `DatabaseName`, `Mode` (`NewDatabase` / `ExistingDatabase`), `AutoConfigure` (default `true`) |
| Naming | `Schema`, `Naming.TableCasing`, `Naming.ColumnCasing` |
| Protection | `Protection.NeverDeleteDatabase`, `Protection.ProtectedSchemas` |
| Migrations | `Migrations.Enabled`, `Folder`, `Assembly`, `ExportScripts`, `ScriptsDirectory` |
| Performance | `ExecutionTimeout`, `MaxBatchSize`, `RetryAttempts` (stored, not yet applied) |
| File storage | `FileStorage.ChunkSize` (255 KiB), `ChunksPerSave`, `VerifyHash` |
| Advanced | `AdditionalProperties` (provider-specific pairs, such as CSV options) |

The fluent helpers are `UseConnection`, `UseNewDatabase`, `UseExistingDatabase(protectedSchemas…)`,
`UseSchema`, `UseCasing`, `UseMigrations`, `WithTimeouts`, `WithMaxBatchSize` and `WithProperty`.

- **`Mode = ExistingDatabase`** makes every builder refuse to drop the database or any schema.
  Use it for any store your application doesn't own.
- Settings are validated at registration; errors throw `TernaryDataSettingsException`.
- `TernaryDataSettings` round-trips named data sources to JSON (`ToJson`, `FromJson`, `WriteToFile`,
  which replaces only the `TernaryData` section, and `FromFile`).

Every provider's `UseXDataSource` method has the same three forms: an `Action<DatabaseSettings>`, a
`DatabaseSettings` instance, or `(IConfiguration, name)`. Each also accepts an optional last argument
that configures the provider's own options (for EF providers, the `DbContextOptionsBuilder`), which
runs after the provider's defaults:

```csharp
services.UseMsSqlDataSource<IShopRecord>(s => s.UseConnection(connectionString),
    options => options.LogTo(Console.WriteLine));
```

### Step 3: use the provider

The provider class you register (Part 2) is a singleton. Inject it directly:

```csharp
public class OrderService(ShopProvider shop)
{
    public async Task<Order> PlaceAsync(Key customerId, decimal total, CancellationToken ct)
    {
        var customer = await shop.FetchAsync<Customer>(customerId, ct);   // RecordNotFoundException if missing
        return await shop.InsertAsync(new Order { Customer = customer, Total = total }, ct);
    }

    public IEnumerable<Order> Open()
        => shop.Find<Order>(q => q.Where(o => o.Status == OrderStatus.Open)
                                  .OrderBy(o => o.PlacedOn)
                                  .ToList());
}
```

| Operation | Forms (each has an `…Async` twin) |
| --- | --- |
| `Fetch<T>` | by key, by keys |
| `Find<T>` | a function over `IQueryable<T>` returning one record or many |
| `Insert<T>` | a record, records, or an `Action<T>` that fills a new one |
| `Update<T>` | a record, records, or a query whose results are updated |
| `Upsert<T>` | a record or records |
| `Delete<T>` | by key, keys, record, records, or a query action |

- Every call opens a fresh data source, works, saves and disposes it, so calls are independent and
  the provider is safe to share.
- Async calls are async from end to end. Prefer them on servers.
- The **non-generic** overloads (`Insert(IRecord)`, `Fetch(Type, IKey)`, ...) dispatch by the record's
  runtime type, so a mixed list of records can be written in one call.
- For work that needs one connection across several steps, use `Execute<TSource>(db => …)` or
  `OpenDataSource()`. A data source **tracks** writes and saves them when it's saved **or disposed**.
- `[ReadOnlyAccess]` on a data source class makes every write throw `ReadOnlyDataSourceException`.

### Step 4: build the store

Each provider registers a **builder** (`XDataSourceBuilder<TData>`, transient) that creates and
changes the physical store. Resolve it and call what you need at startup or from an admin tool:

```csharp
var builder = app.Services.GetRequiredService<SqliteDataSourceBuilder<ShopDb>>();
var result = builder.UpdateDatabase();          // creates what's missing, or applies migrations
if (!result.IsSuccess)
    throw new InvalidOperationException(result.Message, result.Exception);
```

| Call | What it does |
| --- | --- |
| `TestConnection` | Checks the connection. |
| `CreateDatabase(dropIfExists)` / `UpdateDatabase` / `DeleteDatabase` | The whole store. |
| `CreateSchema` / `UpdateSchema` / `DeleteSchema` | This data source's schema(s). |
| `CreateTables` / `UpdateTables` / `DeleteTables` | Only this data source's tables. `CreateTables` creates just the missing ones, so it's safe to repeat and on a shared database. |
| `GenerateCreateScript` | The DDL as text. |
| `CreateMigration(name)` / `ApplyMigrations` / `ListMigrations` / `DeleteMigration` / `GenerateMigrationScript` | EF Core migrations, where the provider supports them. |

Every call returns a `BuildResult`: a `Status` whose values are HTTP codes (`Succeeded` 200,
`NoChanges` 208, `Refused` 403, `Failed` 500, `NotSupported` 501), a `Message`, and the `Exception`
behind a failure. `IsSuccess` covers `Succeeded` and `NoChanges`. Protection settings and
`ExistingDatabase` mode produce `Refused`, never an exception.

### File storage

Providers with a file store (SQL Server, PostgreSQL, MySQL, SQLite, MongoDB and LiteDB) store files in
the same database: `provider.Upload(FileRecord.FromPath(path))`, `Download(id)`, `UpdateFile`,
`DeleteFile`. EF stores keep content as 255 KiB chunks, streamed and hash-checked; LiteDB uses its own
file storage.

On top of that, `FileCatalog` keeps files and folders across several storages (the database, local
or UNC folders through `PathStorageProvider`, or your own `IStorageProvider`), with rules, links to
records, resumable uploads in parts, scans, copies, moves between storages and an events outbox. A
record's string property marked `[DataType(DataType.Upload)]` names a catalog file, and saving the
record links it. See the [file storage source](../src/Gears.Framework/Data/FileStorage).

### Logging

Everything logs through the injected `ILoggerFactory`: model decisions at Trace, per-operation timings
at Debug, lifecycle and throughput at Information. EF providers also forward EF's own logs (such as
`Microsoft.EntityFrameworkCore.Database.Command`).

---

## Part 2: Providers

### The pattern

Every provider is used the same way:

1. Reference the provider package.
2. Derive a **data source** and a **provider** for your record interface, in the interface's assembly.
3. Register with `services.UseXDataSource<IYourRecord>(...)`.
4. Inject the provider, and build the store with its builder.

For the EF Core providers the two classes are always the same shape. SQL Server:

```csharp
public class ShopDb : MsSqlDataSource<ShopDb, IShopRecord>
{
    public ShopDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger) { }
}

public class ShopProvider : MsSqlDataSourceProvider<ShopDb, IShopRecord>
{
    public ShopProvider(ILogger<ShopProvider> logger, MsSqlDataSourceFactory factory)
        : base(logger, factory) { }
}

services.UseMsSqlDataSource<IShopRecord>(s => s
    .UseConnection("Server=.;Database=Shop;Integrated Security=True")
    .UseSchema("sales"));
```

Swap in the classes from this table to use another store:

| Provider | Data source base | Provider base | Factory | Register with |
| --- | --- | --- | --- | --- |
| SQL Server | `MsSqlDataSource<TData, TRecord>` | `MsSqlDataSourceProvider<TData, TRecord>` | `MsSqlDataSourceFactory` | `UseMsSqlDataSource` |
| PostgreSQL | `PgSqlDataSource<TData, TRecord>` | `PgSqlDataProvider<TData, TRecord>` | `PgSqlDataSourceFactory` | `UsePgSqlDataSource` |
| MySQL | `MySqlDataSource<TData, TRecord>` | `MySqlDataSourceProvider<TData, TRecord>` | `MySqlDataSourceFactory` | `UseMySqlDataSource` |
| SQLite | `SqliteDataSource<TData, TRecord>` | `SqliteProvider<TData, TRecord>` | `SqliteDataSourceFactory` | `UseSqliteDataSource` |
| DuckDB | `DuckDbDataSource<TData, TRecord>` | `DuckDbDataSourceProvider<TData, TRecord>` | `DuckDbDataSourceFactory` | `UseDuckDbDataSource` |
| Snowflake | `SnowflakeDataSource<TData, TRecord>` | `SnowflakeDataSourceProvider<TData, TRecord>` | `SnowflakeDataSourceFactory` | `UseSnowflakeDataSource` |
| MongoDB | `MongoDbDataSource<TData, TRecord>` | `MongoDbDataProvider<TData, TRecord>` | `MongoDbDataSourceFactory` | `UseMongoDbDataSource` |
| Cosmos DB | `CosmosDataSource<TData, TRecord>` | `CosmosDataSourceProvider<TData, TRecord>` | `CosmosDataSourceFactory` | `UseCosmosDataSource` |

The non-EF providers differ only in their data source's constructor:

```csharp
// LiteDB
public class ShopDb : LiteDbDataSource<ShopDb, IShopRecord>
{
    public ShopDb(LiteDbOptions options, DatabaseSettings settings, ILogger logger)
        : base(options, settings, logger) { }
}
public class ShopProvider : LiteDbDataProvider<ShopDb, IShopRecord>
{
    public ShopProvider(ILogger<ShopProvider> logger, LiteDbDataSourceFactory factory)
        : base(logger, factory) { }
}
services.UseLiteDbDataSource<IShopRecord>(s => s.UseConnection("Filename=data/shop.db"));

// Excel workbook
public class InventoryBook : SpreadsheetDataSource<IInventoryRecord>
{
    public InventoryBook(DatabaseSettings settings, ILogger logger, WorkbookDatabase<IInventoryRecord> database)
        : base(settings, logger, database) { }
}
public class InventoryProvider : SpreadsheetDataSourceProvider<InventoryBook, IInventoryRecord>
{
    public InventoryProvider(ILogger<InventoryProvider> logger, SpreadsheetDataSourceFactory factory)
        : base(logger, factory) { }
}
services.UseSpreadsheetDataSource<IInventoryRecord>(s => s.UseConnection("Filename=data/inventory.xlsx;AutoSave=true"));

// CSV: no subclasses; one record type per file, columns mapped by [DbColumn]
services.UseCsvDataSource<ICustomerRecord>(s => s.UseConnection("Filename=data/customers.csv;ReadOnly=true"));
```

### Choosing a provider

| Provider | Schemas | Relations (`DbHasOne`/`Many`) | Owned types | Concurrency (`[DbVersion]`) | Migrations | File store |
| --- | --- | --- | --- | --- | --- | --- |
| SQL Server | ✓ (`dbo`) | ✓ | table-split | `rowversion` | ✓ | ✓ |
| PostgreSQL | ✓ (`public`) | ✓ | table-split | `xid` | ✓ | ✓ |
| MySQL | — | ✓ | table-split | not mapped | ✓ | ✓ |
| SQLite | — | ✓ | table-split / own table | emulated | ✓ | ✓ |
| DuckDB | ✓ (`main`) | ✓, no cascades | ✓ | BIGINT token | ✓ | — |
| Snowflake | ✓ (`PUBLIC`) | via the upstream EF provider | via the upstream EF provider | NUMBER token | ✓ | — |
| MongoDB | — | not stored | embedded | incremented token | — | ✓ |
| Cosmos DB | — | not supported | embedded | ETag | — | — |
| LiteDB | — | stored as `DbRef`s, no `Include` | embedded | — | — | ✓ (native) |
| CSV | — | — | — | — | — | — |
| Spreadsheet | — | — | — | row hash | — | — |

The provider READMEs cover each store's connection string, key storage, index options (such as
`[MsSqlIndex]` and `[PgSqlIndex]`, which extend `[DbIndex]`) and its limits. Some to know before you
choose:

- **MongoDB** needs a replica set (EF's provider saves in transactions). Store related ids as plain
  properties, or embed with `[DbOwnsOne]`.
- **Cosmos DB** needs `DatabaseName`, partitions on `/id`, and has no secondary unique indexes.
- **DuckDB** file databases have one writer at a time; use `Data Source=:memory:?cache=shared` for a
  shared in-memory store (plain `:memory:` is refused).
- **SQLite** has no schemas, so `Schema` settings are ignored. Avoid `Cache=Shared`.
- **Snowflake** tables have no ordinary indexes, so `[DbIndex]` is logged and ignored (no enforced
  uniqueness). It depends on the third-party, LGPL-3.0 `EFCore.Snowflake` provider.
- **CSV and Spreadsheet** load the file into memory. CSV changes are written with `SaveNewFile`. A
  workbook is saved with `SaveChanges`, or on every call with `AutoSave=true`.

### Several stores in one application

Register as many record interfaces as you need, each with its own provider and settings:

```csharp
services.UsePgSqlDataSource<IShopRecord>(configuration, "Shop");
services.UsePgSqlDataSource<ICrmRecord>(s => s
    .UseConnection(crmConnection)
    .UseExistingDatabase("crm"));             // someone else's database: never dropped
services.UseSpreadsheetDataSource<IInventoryRecord>(configuration, "Inventory");
```

Each data source keeps the settings it was registered with. A provider's file store uses the
settings of the first interface registered on it.

### Writing a new provider

Follow MsSql for an EF Core-backed store: an assembly marked
`[assembly: TernaryData(DataSourceProvider.X)]`, a data source over
`EFCoreDataSource<TData, TRecord, Key>` that overrides only the model-building hooks its engine needs,
thin provider, factory and builder subclasses, and a `UseXDataSource` extension set copied from
`MsSqlBuilderExtensions`. For a store EF can't reach, follow LiteDb or Csv and derive from
`DatabaseSource<TRecord, Key>` or `DataSource<TRecord, Key>` with your own factory. Add a test project
that runs the shared suites in `tests/Gears.Data.Tests.Shared`.

---

## Part 3: The REST API

Gears.Framework exposes every registered record interface over REST with no per-record code. Its
`DynamicController` maps HTTP verbs onto the provider calls from Part 1.

### Setup

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.UseSqliteDataSource<IShopRecord>(builder.Configuration, "Shop");   // any providers

builder.Services.AddAuthentication(/* your scheme */);
builder.Services.AddAuthorization();
builder.Services.AddControllers().AddTernaryDataApi();

var app = builder.Build();
app.UseTernaryDataApi();          // optional: JSON bodies for unhandled exceptions
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
```

- Every route requires an **authenticated user** (`[Authorize]`), so configure authentication first.
- `AddTernaryDataApi` registers the controllers, the JSON converters for `Key` and `TimeStamp`, and an
  `IDataSourceProviderResolver` built from every `UseXDataSource` registration. Register your own
  `DataSourceProviderResolver` first to control which interfaces are exposed.

### Routes

The interface is written in train case without the `I` (`IShopRecord` → `shop-record`), and the
record by its class name in any case, with or without hyphens (`OrderLine`, `order-line`).

| Method | Route | Does |
| --- | --- | --- |
| `GET` | `api/{interface}/{record}/{key}` | Fetch one record |
| `GET` | `api/{interface}/{record}?id=a&id=b` | Fetch several |
| `GET` | `api/{interface}/{record}?skip=0&take=100` | A page in natural order (`take` ≤ 1000) |
| `POST` | `api/{interface}/{record}/query` | Filter, sort and page: `{ items, total }` |
| `POST` | `api/{interface}/{record}` | Insert an object (201 with `Location`) or an array (200) |
| `PUT` | `api/{interface}/{record}/{key}` / `api/{interface}/{record}` | Update one, or several each with its id |
| `POST` | `api/{interface}/{record}/upsert` | Upsert an object or an array |
| `DELETE` | `api/{interface}/{record}/{key}` / `?id=a&id=b` | Delete one or several |
| `GET` / `PUT` | `api/{interface}/{record}/{key}/{relation}` | Read or replace a has-many relation (EF providers) |
| `POST` | `api/{interface}/{record}/related/{relation}` | A has-many relation for several keys at once |

Keys are 24 hex digits for Gears.Framework's own records. For an `ExternalRecord` they are its key
values, with a composite's values comma-separated in key order (`7,2`).

The query body uses the [query model](../src/Gears.Framework/Data/Query/README.md)'s filters. Fields are the record type's property names:

```http
POST api/shop-record/order/query
{
  "filter": {
    "kind": "group", "logic": "And",
    "children": [
      { "kind": "condition", "field": "Status", "operator": "Equals", "value": "Open" },
      { "kind": "condition", "field": "Total", "operator": "GreaterThan", "value": "100" }
    ]
  },
  "sort": [ { "field": "PlacedOn", "descending": true } ],
  "skip": 0,
  "take": 50
}
```

When the provider can't translate part of a query (SQLite comparing decimals, for instance), it's
matched in memory instead.

`files` and `storage` routes under each interface serve its file catalog: uploads (streamed, or
resumable in parts), downloads with `Range` support, links between files and records, and a file
explorer's listing, rename, move, copy and transfer. They use the `IFileCatalog` you register in DI,
or else one over the interface's own file store. `files`, `storage` and `builder` are reserved, so
record types with those names can't be reached. See the [controllers](../src/Gears.Framework/Data/Controllers)
for every route.

### Responses and errors

- `Key` is written as 24 hex characters (or the placeholder's number, GUID or text), and
  `TimeStamp` round-trips as base64 or a number, so concurrency tokens survive a read and an update.
- Errors are `{ "detail": "..." }`:

| Status | When |
| --- | --- |
| 400 | An invalid key, body or query |
| 403 | A write to a `[ReadOnlyAccess]` data source, or a file rule's refusal |
| 404 | An unknown interface, record type or record |
| 409 | A unique index or foreign key violation, or a file rule's conflict |
| 501 | An operation the provider doesn't support |

### The builder API (opt-in)

`AddTernaryDataBuilderApi()` also exposes each data source's builder from Part 1, so stores can be
created, migrated and dropped over REST. It's opt-in because these calls can drop databases, and every
route requires the `TernaryData.Builder` policy:

```csharp
builder.Services.AddAuthorization(o =>
    o.AddPolicy(BuilderController.PolicyName, p => p.RequireRole("admin")));
builder.Services.AddControllers().AddTernaryDataBuilderApi();   // includes AddTernaryDataApi
```

Without your own policy, it's "any authenticated user". Routes are under `api/{interface}/builder`
(and `api/{interface}/builder/files` for the file store): `database`, `schema`, `tables`, `script`,
`connection` and `migrations`. Each answers with the `BuildResult`'s status code and the log the
builder wrote during the call.

---

## Building and testing

```bash
dotnet build Gears.Framework.slnx
dotnet test Gears.Framework.slnx --filter "Category!=Performance"
```

Server providers run against the server in their environment variable (`TERNARY_MSSQL`,
`TERNARY_PGSQL`, `TERNARY_MYSQL`, `TERNARY_MONGODB`, `TERNARY_COSMOS`), else a Testcontainers
container. Start Docker first, or those tests skip. Snowflake runs only with `TERNARY_SNOWFLAKE` set.

## License

See [LICENSE](../LICENSE).
