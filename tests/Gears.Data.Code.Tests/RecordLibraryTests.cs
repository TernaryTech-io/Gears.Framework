using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Gears.Code;
using Gears.Data.Sqlite;
using Gears.Data.Types;

namespace Gears.Data.Code.Tests;

public class RecordLibraryTests
{
    /// <summary>An "Online Shop" category: products, orders and their lines.</summary>
    private static CodeAssembly OnlineShop(DataSourceProvider provider)
    {
        var assembly = CodeAssembly.Create($"Shop{provider}").WithVersion(1, 0, 0);
        var shop = assembly.HasCategory("Online Shop", "Everything the shop sells and records.");

        var product = assembly.HasRecord(shop, "Product");
        product.HasProperty<string>("Name").Required().MaxLength(200).Display("Product name");
        product.HasProperty<decimal>("Price").Precision(18, 2).Format(DataTypeFormat.Currency).Range(0, 1_000_000);
        product.HasProperty<string>("Status").Nullable().DbDefault("active");
        product.HasProperty<string>("Sku").Nullable().Indexed(unique: true).Matches("^[A-Z0-9-]+$");

        var order = assembly.HasRecord(shop, "Order");
        order.HasProperty<DateTime>("Placed");
        var line = assembly.HasRecord(shop, "OrderLine");
        line.HasProperty<int>("Quantity");

        if (provider.SupportsNavigations())
        {
            order.HasMany("Lines", line, DbRelationType.ToOne, "Order");
            line.HasOne("Order", order, DbRelationType.ToMany, "Lines");
            line.HasOne("Product", product);
        }

        return assembly.HasDataSources(provider);
    }

    [Theory]
    [InlineData("Online Shop", "IOnlineShop")]
    [InlineData("online_shop", "IOnlineShop")]
    [InlineData("IPerson", "IPerson")]
    [InlineData("Inventory", "IInventory")]
    [InlineData("2024 sales", "I2024Sales")]
    public void CategoryNames_BecomeRecordInterfaces(string category, string expected)
        => Assert.Equal(expected, RecordSpecExtensions.CategoryInterfaceName(category));

    [Fact]
    public void Generate_WritesRecordsAndDataSourceClasses()
    {
        var code = CSharpGenerator.Generate(OnlineShop(DataSourceProvider.PgSql)).GetValueOrThrow();
        string File(string name) => code.Sources.Single(f => f.Path == $"{name}.g.cs").Content;

        Assert.Contains("public interface IOnlineShop : IRecord", File("IOnlineShop"));
        var product = File("Product");
        Assert.Contains("public partial class Product : RecordBase, IOnlineShop", product);
        Assert.Contains("[Required]", product);
        Assert.Contains("[MaxLength(200)]", product);
        Assert.Contains("[DbColumn(Precision = 18, Scale = 2)]", product);
        Assert.Contains("[DbDefaultValue(\"active\")]", product);
        Assert.Contains("[DbFormat(DataTypeFormat.Currency)]", product);
        Assert.Contains("[DbIndex(Unique = true)]", product);
        Assert.Contains("[DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = \"Order\")]", File("Order"));
        Assert.Contains("public List<OrderLine> Lines { get; set; } = [];", File("Order"));

        var db = File("OnlineShopDb");
        Assert.Contains("public partial class OnlineShopDb : PgSqlDataSource<OnlineShopDb, IOnlineShop>", db);
        Assert.Contains("public OnlineShopDb(DatabaseSettings settings, DbContextOptions options, ILogger logger) : base(settings, options, logger)", db);
        Assert.Contains("public OnlineShopProvider(ILogger<OnlineShopProvider> logger, PgSqlDataSourceFactory factory) : base(logger, factory)", File("OnlineShopProvider"));
    }

    [Theory]
    [InlineData(DataSourceProvider.Sqlite)]
    [InlineData(DataSourceProvider.MsSql)]
    [InlineData(DataSourceProvider.PgSql)]
    [InlineData(DataSourceProvider.MySql)]
    [InlineData(DataSourceProvider.Snowflake)]
    [InlineData(DataSourceProvider.Cosmos)]
    [InlineData(DataSourceProvider.DuckDb)]
    [InlineData(DataSourceProvider.MongoDb)]
    [InlineData(DataSourceProvider.LiteDb)]
    public void GeneratedLibrary_CompilesForEveryProvider(DataSourceProvider provider)
    {
        LoadProviderAssemblies();
        var result = CodeCompiler.Compile(OnlineShop(provider));

        Assert.True(result.Success, result.ToString());
    }

    [Fact]
    public void Parse_ReadsTheGeneratedLibraryBack()
    {
        LoadProviderAssemblies();
        var spec = OnlineShop(DataSourceProvider.Sqlite);
        var result = CSharpParser.Parse(CSharpGenerator.Generate(spec).GetValueOrThrow());
        var parsed = result.GetValueOrThrow();
        // The source-name preset is a library setting, not something code can carry: re-apply it.
        parsed.AsRecordLibrary();

        Assert.DoesNotContain(result.Warnings, w => w.Id == CodeDiagnosticIds.UnresolvedSourceType);
        var db = parsed.Classes.Single(c => c.Name == "OnlineShopDb");
        Assert.Equal(CodeConstructorInitializerKind.Base, db.Constructors.Single().Initializer!.Kind);
        Assert.True(CodeSpecNormalizer.AreEquivalent(spec, parsed), result.ToString());
    }

    [Fact]
    public void ChangingProvider_ReplacesTheDataSourceClasses()
    {
        var assembly = OnlineShop(DataSourceProvider.Sqlite);
        assembly.HasDataSources(DataSourceProvider.LiteDb);

        Assert.Single(assembly.Classes, c => c.Name == "OnlineShopDb");
        Assert.Equal("LiteDbDataSource", assembly.Classes.Single(c => c.Name == "OnlineShopDb").BaseClass!.Name);
    }

    /// <summary>
    /// The end-to-end path Gears relies on: a spec becomes an assembly at runtime, Gears.Data
    /// discovers its data source and provider, creates the database and runs CRUD.
    /// </summary>
    [Fact]
    public void GeneratedLibrary_CreatesADatabaseAndRunsCrud()
    {
        LoadProviderAssemblies();
        var compiled = CodeCompiler.Compile(OnlineShop(DataSourceProvider.Sqlite)).GetValueOrThrow();
        using var context = compiled.LoadCollectible();
        const string name = "ShopSqlite";
        var shop = context.GetType($"{name}.IOnlineShop");
        var dataSource = context.GetType($"{name}.OnlineShopDb");
        var providerType = context.GetType($"{name}.OnlineShopProvider");
        var productType = context.GetType($"{name}.Product");

        var path = Path.Combine(Path.GetTempPath(), "gears-data-code-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connectionString = $"Data Source={path};Foreign Keys=True";
        try
        {
            var services = new ServiceCollection()
                .AddLogging(b => b.SetMinimumLevel(LogLevel.Warning))
                .UseSqliteDataSource(shop, new DatabaseSettings().UseConnection(connectionString).UseNewDatabase());
            using (var sp = services.BuildServiceProvider())
            {
                var builder = (IDataSourceBuilder)sp.GetRequiredService(typeof(SqliteDataSourceBuilder<>).MakeGenericType(dataSource));
                Assert.True(builder.CreateDatabase(true).IsSuccess);

                var provider = (IDataSourceProvider)sp.GetRequiredService(providerType);
                var product = (IRecord)Activator.CreateInstance(productType)!;
                productType.GetProperty("Name")!.SetValue(product, "Widget");
                productType.GetProperty("Price")!.SetValue(product, 9.99m);
                var saved = provider.Insert(product);

                var fetched = provider.Fetch(productType, saved.Id);
                Assert.Equal("Widget", productType.GetProperty("Name")!.GetValue(fetched));
                Assert.Equal(9.99m, productType.GetProperty("Price")!.GetValue(fetched));
            }
            // Only this file's pool: ClearAllPools would close other tests' connections.
            using (var own = new Microsoft.Data.Sqlite.SqliteConnection(connectionString))
                Microsoft.Data.Sqlite.SqliteConnection.ClearPool(own);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
                File.Delete(file);
        }
    }

    /// <summary>
    /// A "CRM" category over an existing database's tables: customers with an identity key, and
    /// order lines with a composite key and an unconventional foreign key (<c>cust</c>).
    /// </summary>
    private static CodeAssembly Crm(string name, DataSourceProvider provider, bool readOnly)
    {
        var assembly = CodeAssembly.Create(name).WithVersion(1, 0, 0);
        var crm = assembly.HasCategory("Crm Database");
        var customer = assembly.HasExternalRecord(crm, "CrmCustomer", "crm_customers");
        customer.HasProperty<int>("CustomerId").Column("customer_id").AsKey(generated: KeyGeneration.Database);
        // [Required] brings in DataAnnotations, whose KeyAttribute [Key] mustn't be mistaken for.
        customer.HasProperty<string>("FullName").Column("full_name").Required().MaxLength(100).StoreType("VARCHAR(100)");
        var line = assembly.HasExternalRecord(crm, "CrmOrderLine", "crm_order_lines");
        line.HasProperty<int>("OrderNo").Column("order_no").AsKey(0, KeyGeneration.None);
        line.HasProperty<int>("LineNo").Column("line_no").AsKey(1, KeyGeneration.None);
        line.HasProperty<int>("Cust").Column("cust");
        line.HasOne("Customer", customer).ForeignKey("Cust");
        assembly.HasDataSource(crm, provider, readOnly);
        return assembly;
    }

    [Fact]
    public void Generate_WritesExternalRecords()
    {
        var code = CSharpGenerator.Generate(Crm("CrmCode", DataSourceProvider.Sqlite, readOnly: true)).GetValueOrThrow();
        string File(string name) => code.Sources.Single(f => f.Path == $"{name}.g.cs").Content;

        var customer = File("CrmCustomer");
        Assert.Contains("[DbTable(\"crm_customers\")]", customer);
        Assert.Contains("public partial class CrmCustomer : ExternalRecord, ICrmDatabase", customer);
        Assert.Contains("Generated = KeyGeneration.Database", customer);
        Assert.Contains("TypeName = \"VARCHAR(100)\"", customer);
        var line = File("CrmOrderLine");
        Assert.Contains("Order = 1", line);
        Assert.Contains("ForeignKey = \"Cust\"", line);
        Assert.Contains("[ReadOnlyAccess]", File("CrmDatabaseDb"));
    }

    /// <summary>A spreadsheet's sheets: the framework's own API data source, whose client the application registers.</summary>
    [Fact]
    public void GeneratedExternalRecords_CompileForAnApi()
    {
        LoadProviderAssemblies();
        var spec = Crm("CrmApi", DataSourceProvider.Api, readOnly: false);
        Assert.Contains("public CrmDatabaseDb(ApiDataSourceOptions options, DatabaseSettings settings, ILogger logger) : base(options, settings, logger)",
            CSharpGenerator.Generate(spec).GetValueOrThrow().Sources.Single(f => f.Path == "CrmDatabaseDb.g.cs").Content);
        var result = CodeCompiler.Compile(spec);
        Assert.True(result.Success, result.ToString());
    }

    /// <summary>
    /// External records compile, are found and read and write an existing database's tables (its
    /// own names, keys and foreign key); a read-only data source refuses writes.
    /// </summary>
    [Fact]
    public void GeneratedExternalRecords_ReadAndWriteAnExistingDatabase()
    {
        LoadProviderAssemblies();
        var path = Path.Combine(Path.GetTempPath(), "gears-data-code-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connectionString = $"Data Source={path};Foreign Keys=True";
        try
        {
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE crm_customers (customer_id INTEGER PRIMARY KEY AUTOINCREMENT, full_name VARCHAR(100) NOT NULL);"
                    + "CREATE TABLE crm_order_lines (order_no INT NOT NULL, line_no INT NOT NULL, cust INT NOT NULL REFERENCES crm_customers (customer_id), PRIMARY KEY (order_no, line_no));";
                command.ExecuteNonQuery();
            }

            foreach (var readOnly in new[] { false, true })
            {
                var name = readOnly ? "CrmReadOnly" : "CrmReadWrite";
                var compiled = CodeCompiler.Compile(Crm(name, DataSourceProvider.Sqlite, readOnly)).GetValueOrThrow();
                using var context = compiled.LoadCollectible();
                var crm = context.GetType($"{name}.ICrmDatabase");
                var customerType = context.GetType($"{name}.CrmCustomer");
                var lineType = context.GetType($"{name}.CrmOrderLine");
                var services = new ServiceCollection()
                    .AddLogging(b => b.SetMinimumLevel(LogLevel.Warning))
                    .UseSqliteDataSource(crm, new DatabaseSettings { Mode = DataSourceMode.ExistingDatabase }.UseConnection(connectionString));
                using var sp = services.BuildServiceProvider();
                var provider = (IDataSourceProvider)sp.GetRequiredService(context.GetType($"{name}.CrmDatabaseProvider"));

                var customer = (IRecord)Activator.CreateInstance(customerType)!;
                customerType.GetProperty("FullName")!.SetValue(customer, "Ada Lovelace");
                if (readOnly)
                {
                    Assert.ThrowsAny<TernaryDataException>(() => provider.Insert(customer));
                    // What the read-write pass wrote is read through the read-only one.
                    var read = provider.Fetch(lineType, Key.Of(7, 1));
                    Assert.Equal(1, lineType.GetProperty("Cust")!.GetValue(read));
                    continue;
                }

                var saved = provider.Insert(customer);
                // The identity comes back as the record's key.
                Assert.Equal(Key.Of(1), saved.Id);
                var line = (IRecord)Activator.CreateInstance(lineType)!;
                lineType.GetProperty("OrderNo")!.SetValue(line, 7);
                lineType.GetProperty("LineNo")!.SetValue(line, 1);
                lineType.GetProperty("Cust")!.SetValue(line, 1);
                provider.Insert(line);
                var fetched = provider.Fetch(lineType, Key.Of(7, 1));
                Assert.NotNull(fetched);
                customerType.GetProperty("FullName")!.SetValue(saved, "Ada King");
                provider.Update(saved);
                Assert.Equal("Ada King", customerType.GetProperty("FullName")!.GetValue(provider.Fetch(customerType, Key.Of(1))));
            }
        }
        finally
        {
            using (var own = new Microsoft.Data.Sqlite.SqliteConnection(connectionString))
                Microsoft.Data.Sqlite.SqliteConnection.ClearPool(own);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
                File.Delete(file);
        }
    }

    /// <summary>Loads each provider assembly, so the compiler finds them by name among loaded assemblies.</summary>
    private static void LoadProviderAssemblies()
    {
        _ = typeof(SqliteDataSourceFactory).Assembly;
        _ = typeof(MsSql.MsSqlDataSourceFactory).Assembly;
        _ = typeof(PgSql.PgSqlDataSourceFactory).Assembly;
        _ = typeof(MySql.MySqlDataSourceFactory).Assembly;
        _ = typeof(Snowflake.SnowflakeDataSourceFactory).Assembly;
        _ = typeof(Cosmos.CosmosDataSourceFactory).Assembly;
        _ = typeof(DuckDb.DuckDbDataSourceFactory).Assembly;
        _ = typeof(MongoDb.MongoDbDataSourceFactory).Assembly;
        _ = typeof(LiteDb.LiteDbDataSourceFactory).Assembly;
        _ = typeof(Microsoft.EntityFrameworkCore.DbContextOptions).Assembly;
        _ = typeof(ILogger).Assembly;
    }
}
