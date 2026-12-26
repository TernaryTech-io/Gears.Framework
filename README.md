# Gears.Framework

The code-first foundation of Gears, a low-code builder for data-driven applications.

Gears.Framework gives low-code and code-first development the same infrastructure. It puts databases
and files behind one API, and turns descriptions of your types into real C# code and back again. Its
features primarily support the Gears application, but you can use the library on its own in any .NET
project.

- **One data API for 11 stores.** Nine database providers and two file-based providers share the same
  `Fetch`, `Find`, `Insert`, `Update`, `Upsert` and `Delete` calls.
- **Mapping from attributes.** Describe your records once, and each provider builds its mapping from
  them.
- **REST with no per-record code.** Expose every registered record type through ASP.NET Core.
- **Code from a spec.** Build C# files, projects and in-memory assemblies from a JSON spec or a fluent
  API, and parse C# projects back into a spec.

> Gears.Framework is early and actively evolving, so APIs may change. It targets `net10.0`.

## Working with data

Reference the package for your store, such as `Gears.Data.Sqlite`. It brings Gears.Framework in.

Define a record interface and its records, plus a small data source and provider class, all in the same
assembly:

```csharp
using Gears.Data;
using Gears.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public interface IShopRecord : IRecord { }

[DbTable("customers")]
public class Customer : RecordBase, IShopRecord
{
    public string Name { get; set; } = string.Empty;

    [DbIndex(Unique = true)]
    public string Email { get; set; } = string.Empty;
}

public class ShopDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
    : SqliteDataSource<ShopDb, IShopRecord>(settings, options, logger);

public class ShopProvider(ILogger<ShopProvider> logger, SqliteDataSourceFactory factory)
    : SqliteProvider<ShopDb, IShopRecord>(logger, factory);
```

Register the store, create its tables, and use the provider:

```csharp
services.UseSqliteDataSource<IShopRecord>(s => s.UseConnection("Data Source=shop.db"));

// Once the service provider is built:
var result = app.GetRequiredService<SqliteDataSourceBuilder<ShopDb>>().UpdateDatabase();
if (!result.IsSuccess)
    throw new InvalidOperationException(result.Message, result.Exception);

var shop = app.GetRequiredService<ShopProvider>();
var added = await shop.InsertAsync(new Customer { Name = "Ada", Email = "ada@example.com" });
var customer = await shop.FetchAsync<Customer>(added.Id);
var matches = shop.Find<Customer>(q => q.Where(c => c.Name.StartsWith("A")).ToList());
```

To move to another store, swap the provider package, the two base classes and the registration call. An
application can also use several stores at once.

### Providers

| Store | Package | Migrations | File store |
| --- | --- | --- | --- |
| SQL Server | [Gears.Data.MsSql](https://github.com/TernaryTech-io/Gears.Data.MsSql) | ✓ | ✓ |
| PostgreSQL | [Gears.Data.PgSql](https://github.com/TernaryTech-io/Gears.Data.PgSql) | ✓ | ✓ |
| MySQL | [Gears.Data.MySql](https://github.com/TernaryTech-io/Gears.Data.MySql) | ✓ | ✓ |
| SQLite | [Gears.Data.Sqlite](https://github.com/TernaryTech-io/Gears.Data.Sqlite) | ✓ | ✓ |
| DuckDB | [Gears.Data.DuckDb](https://github.com/TernaryTech-io/Gears.Data.DuckDb) | ✓ | — |
| Snowflake | [Gears.Data.Snowflake](https://github.com/TernaryTech-io/Gears.Data.Snowflake) | ✓ | — |
| MongoDB | [Gears.Data.MongoDb](https://github.com/TernaryTech-io/Gears.Data.MongoDb) | — | ✓ |
| Azure Cosmos DB | [Gears.Data.Cosmos](https://github.com/TernaryTech-io/Gears.Data.Cosmos) | — | — |
| LiteDB | [Gears.Data.LiteDb](https://github.com/TernaryTech-io/Gears.Data.LiteDb) | — | ✓ |
| CSV file | [Gears.Data.Csv](https://github.com/TernaryTech-io/Gears.Data.Csv) | — | — |
| Excel workbook | [Gears.Data.Spreadsheet](https://github.com/TernaryTech-io/Gears.Data.Spreadsheet) | — | — |

Stores differ in how they handle relations, owned types and concurrency. The
[data guide](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-data.md#choosing-a-provider) compares them.

### Also included

- **Existing databases:** map tables another application owns with `ExternalRecord`. In
  existing-database mode, builders refuse to drop the database or its schemas.
- **File storage:** store files in the database, or catalog files and folders across several storages,
  with resumable uploads.
- **Query model:** describe filters, sorting, paging and joins as data, and translate them into each
  database's own language.
- **REST API:** `AddTernaryDataApi()` adds routes to read, query and write every registered record type.
  They all require an authenticated user.

## Generating code

Describe types with the fluent API, or load a JSON spec with `CodeSpecJson.LoadFile`. Both give you a
`CodeAssembly` that you can extend, save, generate or compile:

```csharp
using Gears.Code;

var spec = CodeAssembly.Create("Contacts").WithVersion(1, 0, 0);
spec.HasClass("Person")
    .HasProperty(p => p.WithName("first_name").WithType<string>())      // becomes FirstName
    .HasProperty(p => p.WithName("age").WithType<int>().Nullable());

// Write C# files and a project...
var code = CSharpGenerator.Generate(spec).GetValueOrThrow();
CodeWriter.WriteTo("out/Contacts", code);

// ...or compile in memory and use the types straight away.
var compiled = CodeCompiler.Compile(spec).GetValueOrThrow();
using var context = compiled.LoadCollectible();
var person = Activator.CreateInstance(context.GetType("Contacts.Person"));

// Save the spec as JSON, or read a C# project back into one.
var json = spec.ToJson();
var parsed = CSharpParser.ParseProject("out/Contacts/Contacts.csproj").GetValueOrThrow();
```

- **Your code is safe.** Generated classes are partial, so your own code goes in separate files. The
  writer only overwrites or deletes files that carry its marker.
- **Problems are reported, not thrown.** Invalid specs, files and references come back as
  [diagnostics](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-code-diagnostics.md) with stable codes. Compiler errors point to the part of
  the spec that caused them.
- **It builds data libraries too.** A spec can describe records, data sources and providers, so
  generated models work with the data API above.

## Documentation

| Guide | Covers |
| --- | --- |
| [Working with data](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-data.md) | Records, attributes, settings, providers, file storage and the REST API |
| [Query model](https://github.com/TernaryTech-io/Gears.Framework/blob/main/src/Gears.Framework/Data/Query/README.md) | Filters, sorting, joins and the dialect for each database |
| [Code generation](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-code.md) | Specs, generating, compiling and parsing |
| [Template projects](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-code-templates.md) | Generating code into a `dotnet new` template or an existing project |
| [Diagnostics](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-code-diagnostics.md) | Every diagnostic code, and logging |

## Building from source

```bash
dotnet build Gears.Framework.slnx
```

Each test project is an executable, so you can run one directly:

```bash
dotnet run --project tests/Gears.Code.Tests
```

Tests for server databases use the server named in an environment variable, or start a container if
Docker is running. The [data guide](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-data.md#building-and-testing) lists the variables.

## License

[Mozilla Public License 2.0](https://github.com/TernaryTech-io/Gears.Framework/blob/main/LICENSE). Dependencies keep their own licenses. In particular, the
Snowflake provider depends on the third-party, LGPL-3.0 `EFCore.Snowflake` package.
