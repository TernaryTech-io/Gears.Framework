using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Gears.Data.Query;
using Gears.Data.Types;

namespace Gears.Data.Sqlite.Tests;

/// <summary>A record interface served only by the read-only data source below.</summary>
public interface IReadOnlyTestRecord : IRecord
{
}

[DbTable("readonly_notes")]
public class ReadOnlyNote : RecordBase, IReadOnlyTestRecord
{
    public string Text { get; set; } = string.Empty;
}

[ReadOnlyAccess]
public class SqliteReadOnlyDb : SqliteDataSource<SqliteReadOnlyDb, IReadOnlyTestRecord>
{
    public SqliteReadOnlyDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public class SqliteReadOnlyProvider : SqliteProvider<SqliteReadOnlyDb, IReadOnlyTestRecord>
{
    public SqliteReadOnlyProvider(ILogger<SqliteReadOnlyProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>A record interface for column facets: precision, defaults and annotations EF honors.</summary>
public interface IFacetTestRecord : IRecord
{
}

[DbTable("facet_items")]
public class FacetItem : RecordBase, IFacetTestRecord
{
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(50)]
    public string Name { get; set; } = string.Empty;

    [DbColumn(Precision = 18, Scale = 2)]
    public decimal Price { get; set; }

    [DbDefaultValue("new")]
    public string? Status { get; set; }

    [DbDefaultValue("1.50")]
    public decimal Fee { get; set; }

    [DbColumn(TypeName = "TEXT")]
    public string? Notes { get; set; }

    [DbFormat(DataTypeFormat.Percent)]
    public double Discount { get; set; }
}

public class SqliteFacetDb : SqliteDataSource<SqliteFacetDb, IFacetTestRecord>
{
    public SqliteFacetDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public class SqliteFacetProvider : SqliteProvider<SqliteFacetDb, IFacetTestRecord>
{
    public SqliteFacetProvider(ILogger<SqliteFacetProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>A record interface for relations with an explicit foreign key property.</summary>
public interface IShopTestRecord : IRecord
{
}

[DbTable("shop_orders")]
public class ShopOrder : RecordBase, IShopTestRecord
{
    public string Number { get; set; } = string.Empty;

    [DbColumn(Precision = 18, Scale = 2)]
    public decimal Total { get; set; }

    [DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(ShopLine.Order))]
    public List<ShopLine> Lines { get; set; } = [];
}

[DbTable("shop_lines")]
public class ShopLine : RecordBase, IShopTestRecord
{
    public string Product { get; set; } = string.Empty;

    public int Quantity { get; set; }

    /// <summary>The order's key: EF's convention makes it the foreign key of <see cref="Order"/>.</summary>
    public Key? OrderId { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(ShopOrder.Lines))]
    public ShopOrder? Order { get; set; }
}

public class SqliteShopDb : SqliteDataSource<SqliteShopDb, IShopTestRecord>
{
    public SqliteShopDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public class SqliteShopProvider : SqliteProvider<SqliteShopDb, IShopTestRecord>
{
    public SqliteShopProvider(ILogger<SqliteShopProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>
/// A record interface for relations whose foreign keys come from their navigations' names: two
/// has-ones to one type, and one-to-ones declared on one record and on both.
/// </summary>
public interface IStaffTestRecord : IRecord
{
}

[DbTable("staff")]
public class Staff : RecordBase, IStaffTestRecord
{
    public string Name { get; set; } = string.Empty;

    [DbHasOne(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(Desk.Staff))]
    public Desk? Desk { get; set; }
}

[DbTable("refunds")]
public class Refund : RecordBase, IStaffTestRecord
{
    public decimal Amount { get; set; }

    public Key? EmployeeId { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.SingleSided)]
    public Staff? Employee { get; set; }

    public Key? ApprovedById { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.SingleSided)]
    public Staff? ApprovedBy { get; set; }

    /// <summary>One-to-one with no key here: kept on the staff record as <c>RefundCheckedById</c>.</summary>
    [DbHasOne(InverseRelation = DbRelationType.ToOne)]
    public Staff? CheckedBy { get; set; }
}

[DbTable("desks")]
public class Desk : RecordBase, IStaffTestRecord
{
    public string Number { get; set; } = string.Empty;

    [DbHasOne(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(Tests.Staff.Desk))]
    public Staff? Staff { get; set; }
}

public class SqliteStaffDb : SqliteDataSource<SqliteStaffDb, IStaffTestRecord>
{
    public SqliteStaffDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger)
    {
    }
}

public class SqliteStaffProvider : SqliteProvider<SqliteStaffDb, IStaffTestRecord>
{
    public SqliteStaffProvider(ILogger<SqliteStaffProvider> logger, SqliteDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}

/// <summary>Behavior specific to the SQLite builder, file layout and data source.</summary>
public class SqliteSpecificTests : IDisposable
{
    private readonly List<SqliteTestHost> _hosts = [];

    private SqliteTestHost NewHost(Action<DatabaseSettings>? configure = null, bool create = true)
    {
        var host = new SqliteTestHost(configure);
        _hosts.Add(host);
        if (create)
            host.CreateDatabase();
        return host;
    }

    public void Dispose()
    {
        foreach (var host in _hosts)
            host.Dispose();
    }

    [Fact]
    public void MakeIdempotent_GuardsEveryCreateStatement()
    {
        const string script = """
            CREATE TABLE "a" ("Id" INTEGER);
            CREATE UNIQUE INDEX "ux" ON "a" ("Id");
            CREATE INDEX "ix" ON "a" ("Id");
            CREATE TRIGGER "t" AFTER UPDATE ON "a" BEGIN SELECT 1; END;
            CREATE TABLE IF NOT EXISTS "b" ("Id" INTEGER);
            """;
        var result = SqliteDataSourceBuilder<SqliteTestDb>.MakeIdempotent(script);

        Assert.Contains("CREATE TABLE IF NOT EXISTS \"a\"", result);
        Assert.Contains("CREATE UNIQUE INDEX IF NOT EXISTS \"ux\"", result);
        Assert.Contains("CREATE INDEX IF NOT EXISTS \"ix\"", result);
        Assert.Contains("CREATE TRIGGER IF NOT EXISTS \"t\"", result);
        Assert.Contains("CREATE TABLE IF NOT EXISTS \"b\"", result);
        Assert.DoesNotContain("IF NOT EXISTS IF NOT EXISTS", result);
    }

    [Fact]
    public void CreateTables_Twice_IsIdempotent()
    {
        var host = NewHost();
        host.Provider.Insert(new Note { Sequence = 1 });

        Assert.Equal(BuildResultStatus.NoChanges, host.Builder.CreateTables().Status);
        Assert.Equal(BuildResultStatus.NoChanges, host.FileStoreBuilder.CreateTables().Status);

        Assert.Single(host.Provider.Find<Note>(q => q.ToList()));
        Assert.True(host.Log.Contains(LogLevel.Information, "Created 0 missing tables"));
    }

    [Fact]
    public void SchemaOperations_DoNothing_AndSaySo()
    {
        var host = NewHost();

        foreach (var result in new[] { host.Builder.CreateSchema(), host.Builder.UpdateSchema() })
        {
            Assert.Equal(BuildResultStatus.NoChanges, result.Status);
            Assert.True(result.IsSuccess);
            Assert.Equal("SQLite doesn't support schemas, so this does nothing.", result.Message);
        }
    }

    [Fact]
    public void UpdateDatabase_AndUpdateTables_CreateWhatIsMissing()
    {
        var host = NewHost(create: false);

        var created = host.Builder.UpdateDatabase();
        Assert.Equal(BuildResultStatus.Succeeded, created.Status);
        host.Provider.Insert(new Note { Sequence = 1 });

        Assert.Equal(BuildResultStatus.NoChanges, host.Builder.UpdateTables().Status);
        Assert.Single(host.Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void CreateDatabase_CreatesMissingFolders()
    {
        var folder = Path.Combine(SqliteTestHost.Folder, Guid.NewGuid().ToString("N"), "nested", "deeper");
        var host = NewHost(s => s.ConnectionString = $"Data Source={Path.Combine(folder, "app.db")}", create: false);

        Assert.True(host.Builder.CreateDatabase(true).IsSuccess);
        Assert.True(File.Exists(Path.Combine(folder, "app.db")));
    }

    [Fact]
    public void DeleteDatabase_RemovesCompanionFiles()
    {
        var host = NewHost();
        // EF creates SQLite databases in WAL mode, so pooled connections hold -wal/-shm open;
        // release them, then leave the files a crashed process would.
        host.ClearPool();
        File.WriteAllText(host.DatabasePath + "-wal", "");
        File.WriteAllText(host.DatabasePath + "-shm", "");
        File.WriteAllText(host.DatabasePath + "-journal", "");

        Assert.True(host.Builder.DeleteDatabase().IsSuccess);

        Assert.False(File.Exists(host.DatabasePath));
        Assert.False(File.Exists(host.DatabasePath + "-wal"));
        Assert.False(File.Exists(host.DatabasePath + "-shm"));
        Assert.False(File.Exists(host.DatabasePath + "-journal"));
    }

    [Fact]
    public void DeleteDatabase_ReleasesPooledConnections()
    {
        var host = NewHost();
        // Leaves pooled (still open) connections to the file behind.
        host.Provider.Insert(new Note { Sequence = 1 });
        Assert.Single(host.Provider.Find<Note>(q => q.ToList()));

        Assert.True(host.Builder.DeleteDatabase().IsSuccess);
        Assert.False(host.StoreExists);
    }

    [Fact]
    public void DeleteDatabase_WhenFileIsLocked_FailsAndLogsError()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files can only be locked against deletion on Windows.");
        var host = NewHost();
        host.ClearPool();
        using (new FileStream(host.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = host.Builder.DeleteDatabase();
            Assert.Equal(BuildResultStatus.Failed, result.Status);
            Assert.IsAssignableFrom<IOException>(result.Exception);
        }
        Assert.True(host.StoreExists);
        Assert.Contains(host.Log.At(LogLevel.Warning), e => e.Message.Contains("Retrying"));
        Assert.NotEmpty(host.Log.At(LogLevel.Error));
    }

    [Fact]
    public void InMemoryDatabase_HasNoFileToDelete()
    {
        var host = NewHost(s => s.ConnectionString = "Data Source=:memory:", create: false);
        Assert.Null(host.SqliteBuilder.DatabaseFilePath);
        Assert.Equal(BuildResultStatus.NoChanges, host.Builder.DeleteDatabase().Status);
    }

    [Fact]
    public void Chunks_AreStoredAsBlobs()
    {
        var host = NewHost();
        var record = host.Provider.Upload(FileRecord.FromStream(new MemoryStream(new byte[300_000]), "zeros.bin"));
        string table;
        using (var store = (DbContext)host.OpenFileStore())
            table = store.Model.FindEntityType(typeof(DataChunk))!.GetTableName()!;

        using var connection = host.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT typeof(Data), length(Data) FROM \"{table}\" ORDER BY \"Order\"";
        using var reader = command.ExecuteReader();
        var lengths = new List<long>();
        while (reader.Read())
        {
            Assert.Equal("blob", reader.GetString(0));
            lengths.Add(reader.GetInt64(1));
        }
        Assert.Equal([FileStorageSettings.DefaultChunkSize, 300_000 - FileStorageSettings.DefaultChunkSize], lengths);
        Assert.Equal(300_000, record.Size);
    }

    [Fact]
    public void ReadOnlyDataSource_RefusesWrites()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        var provider = new SqliteReadOnlyProvider(host.Services.GetRequiredService<ILogger<SqliteReadOnlyProvider>>(), factory);

        using (var db = factory.OpenDataSource<SqliteReadOnlyDb>())
            Assert.True(db.ReadOnly);
        Assert.Throws<ReadOnlyDataSourceException>(() => provider.Insert(new ReadOnlyNote { Text = "nope" }));

        // The data source itself refuses too, not only the provider: its write calls, and a save
        // of changes made some other way. Disposing it discards them.
        using (var db = factory.OpenDataSource<SqliteReadOnlyDb>())
        {
            Assert.Throws<ReadOnlyDataSourceException>(() => db.Insert(new ReadOnlyNote { Text = "nope" }));
            Assert.Throws<ReadOnlyDataSourceException>(() => db.Delete<ReadOnlyNote>(Key.NewKey()));
            db.Attach(new ReadOnlyNote { Id = Key.NewKey(), Text = "sneaky" }).State = Microsoft.EntityFrameworkCore.EntityState.Added;
            Assert.Throws<ReadOnlyDataSourceException>(() => db.SaveChanges());
        }
    }

    [Fact]
    public void Two_record_interfaces_on_one_provider_keep_their_own_settings()
    {
        // The host registers the shared models (a new database) and the external ones (an existing
        // database) with the same provider; the last registration used to replace the first's.
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        Assert.Equal(DataSourceMode.NewDatabase, ((DatabaseSettings)factory.SettingsFor(typeof(SqliteTestDb))).Mode);
        Assert.Equal(DataSourceMode.ExistingDatabase, ((DatabaseSettings)factory.SettingsFor(typeof(SqliteExternalDb))).Mode);
        Assert.Equal(DataSourceMode.NewDatabase, host.SqliteBuilder.Settings.Mode);
    }

    [Fact]
    public void Keys_hold_an_existing_stores_values_and_compare_by_them()
    {
        Assert.Equal(new Key(5), Key.Of(5L));
        Assert.Equal(Key.Of(5).GetHashCode(), Key.Of(5L).GetHashCode());
        Assert.Equal(5L, new Key(5).LongValue);
        Assert.NotEqual(Key.Of(5), Key.Of(6));
        Assert.Equal(Key.Of("NZ"), Key.Of("NZ"));
        Assert.True(Key.Of("NZ").IsString);
        Assert.Equal("NZ", Key.Of("NZ").ToString());
        var composite = Key.Of(7, 2);
        Assert.True(composite.IsComposite);
        Assert.Equal(Key.Of(7L, 2L), composite);
        Assert.NotEqual(Key.Of(2, 7), composite);
        Assert.Equal("7,2", composite.ToString());
        Assert.Equal(new object[] { 7, 2 }, composite.Values);
        Assert.False(composite.IsNull);
        Assert.NotEqual(Key.Of(5), Key.NewKey());
        // A 12-byte key still compares by its bytes; its hex constructor is unchanged.
        var bytes = Key.NewKey();
        Assert.Equal(bytes, new Key(bytes.ToHexString()));
        Assert.Throws<ArgumentException>(() => Key.Of(1.5));
        Assert.Throws<ArgumentException>(() => Key.Of(1, null!));
    }

    [Fact]
    public void ColumnFacets_AreMappedAndCreated()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();

        using var db = factory.OpenDataSource<SqliteFacetDb>();
        var entity = db.Model.FindEntityType(typeof(FacetItem))!;
        var name = entity.FindProperty(nameof(FacetItem.Name))!;
        var price = entity.FindProperty(nameof(FacetItem.Price))!;
        var status = entity.FindProperty(nameof(FacetItem.Status))!;

        Assert.False(name.IsNullable);
        Assert.Equal(50, name.GetMaxLength());
        Assert.Equal((18, 2), (price.GetPrecision(), price.GetScale()));
        Assert.Equal("new", status.GetDefaultValue());
        Assert.Equal(1.50m, entity.FindProperty(nameof(FacetItem.Fee))!.GetDefaultValue());
        Assert.Equal("TEXT", entity.FindProperty(nameof(FacetItem.Notes))!.GetColumnType());
        Assert.Contains("DEFAULT 'new'", db.Database.GenerateCreateScript());

        db.Database.ExecuteSqlRaw(SqliteDataSourceBuilder<SqliteFacetDb>.MakeIdempotent(db.Database.GenerateCreateScript()));
        var provider = new SqliteFacetProvider(host.Services.GetRequiredService<ILogger<SqliteFacetProvider>>(), factory);
        provider.Insert(new FacetItem { Name = "widget", Price = 9.99m });
        Assert.Equal(9.99m, Assert.Single(provider.Find<FacetItem>(q => q.ToList())).Price);
    }

    [Fact]
    public void Versions_written_outside_TernaryData_read_and_save_again()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        using var db = factory.OpenDataSource<SqliteFacetDb>();
        db.Database.ExecuteSqlRaw(SqliteDataSourceBuilder<SqliteFacetDb>.MakeIdempotent(db.Database.GenerateCreateScript()));
        var provider = new SqliteFacetProvider(host.Services.GetRequiredService<ILogger<SqliteFacetProvider>>(), factory);
        foreach (var name in new[] { "json", "number", "date", "empty", "junk" })
            provider.Insert(new FacetItem { Name = name });

        // As a hand-written INSERT or an import leaves them.
        db.Database.ExecuteSqlRaw("UPDATE facet_items SET Version = '7' WHERE Name = 'number'");
        db.Database.ExecuteSqlRaw("UPDATE facet_items SET Version = '2026-01-31T10:00:00Z' WHERE Name = 'date'");
        db.Database.ExecuteSqlRaw("UPDATE facet_items SET Version = '' WHERE Name = 'empty'");
        db.Database.ExecuteSqlRaw("UPDATE facet_items SET Version = 'not a version' WHERE Name = 'junk'");

        var items = provider.Find<FacetItem>(q => q.ToList()).ToDictionary(i => i.Name);
        Assert.Equal(5, items.Count);
        Assert.False(string.IsNullOrEmpty(items["json"].Version.CreatedBy));
        Assert.Equal(7, items["number"].Version.VersionNum);
        Assert.Equal((1L, new DateTime(2026, 1, 31, 10, 0, 0, DateTimeKind.Utc)), (items["date"].Version.VersionNum, items["date"].Version.UpdatedAt));
        Assert.Equal(1, items["empty"].Version.VersionNum);
        Assert.Equal(1, items["junk"].Version.VersionNum);

        // Read again, the same versions (a conflict check compares them).
        var again = provider.Find<FacetItem>(q => q.ToList()).ToDictionary(i => i.Name);
        Assert.All(items, i => Assert.Equal(i.Value.Version, again[i.Key].Version));

        // Saved through Gears.Data, the version is its JSON again, one up.
        var number = again["number"];
        number.Price = 1;
        provider.Update(number);
        var stored = db.Database.SqlQueryRaw<string>("SELECT Version AS Value FROM facet_items WHERE Name = 'number'").Single();
        Assert.StartsWith("{", stored);
        Assert.Equal(8, provider.Find<FacetItem>(q => q.Where(i => i.Name == "number").ToList()).Single().Version.VersionNum);
    }

    [Theory]
    [InlineData("\"3\"", 3L)]
    [InlineData("  12 ", 12L)]
    [InlineData(null, 1L)]
    [InlineData("{ broken", 1L)]
    public void VersionJsonConverter_reads_what_it_can(string? stored, long number)
    {
        Assert.Equal(number, VersionJsonConverter.Read(stored).VersionNum);
        Assert.Equal(VersionJsonConverter.Read(stored), VersionJsonConverter.Read(stored));
        var written = new Version(4);
        Assert.Equal(written, VersionJsonConverter.Read(System.Text.Json.JsonSerializer.Serialize(written)));
    }

    [Fact]
    public void ForeignKeys_AreNamedAfterTheirNavigations()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        using (var db = factory.OpenDataSource<SqliteStaffDb>())
        {
            var refund = db.Model.FindEntityType(typeof(Refund))!;
            string KeyOf(IReadOnlyEntityType entity, string navigation)
                => string.Join(",", entity.FindNavigation(navigation)!.ForeignKey.Properties.Select(p => p.DeclaringType.ClrType.Name + "." + p.Name));
            // Two has-ones to Staff: each its own key, not both EmployeeId.
            Assert.Equal("Refund.EmployeeId", KeyOf(refund, nameof(Refund.Employee)));
            Assert.Equal("Refund.ApprovedById", KeyOf(refund, nameof(Refund.ApprovedBy)));
            // A one-to-one with no key on its record: {Record}{Navigation}Id on the related one.
            Assert.Equal("Staff.RefundCheckedById", KeyOf(refund, nameof(Refund.CheckedBy)));
            // Declared on both records: configured once, from the ordinal-first (Desk.Staff).
            Assert.Equal("Staff.DeskStaffId", KeyOf(db.Model.FindEntityType(typeof(Desk))!, nameof(Desk.Staff)));
            Assert.Equal("Staff.DeskStaffId", KeyOf(db.Model.FindEntityType(typeof(Staff))!, nameof(Staff.Desk)));
            db.Database.ExecuteSqlRaw(SqliteDataSourceBuilder<SqliteStaffDb>.MakeIdempotent(db.Database.GenerateCreateScript()));
        }
        var provider = new SqliteStaffProvider(host.Services.GetRequiredService<ILogger<SqliteStaffProvider>>(), factory);
        var clerk = provider.Insert(new Staff { Name = "Ana" });
        var manager = provider.Insert(new Staff { Name = "Bo" });
        var saved = provider.Insert(new Refund { Amount = 5m, EmployeeId = clerk.Id, ApprovedById = manager.Id });
        var read = provider.Fetch<Refund>(saved.Id)!;
        Assert.Equal(clerk.Id, read.EmployeeId);
        Assert.Equal(manager.Id, read.ApprovedById);
    }

    [Fact]
    public void ForeignKeyProperty_SetsTheRelation_AndQueriesTranslate()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        using (var db = factory.OpenDataSource<SqliteShopDb>())
        {
            var key = db.Model.FindEntityType(typeof(ShopLine))!.FindProperty(nameof(ShopLine.OrderId))!;
            Assert.False(key.IsShadowProperty());
            Assert.True(key.IsForeignKey());
            db.Database.ExecuteSqlRaw(SqliteDataSourceBuilder<SqliteShopDb>.MakeIdempotent(db.Database.GenerateCreateScript()));
        }
        var provider = new SqliteShopProvider(host.Services.GetRequiredService<ILogger<SqliteShopProvider>>(), factory);
        var first = provider.Insert(new ShopOrder { Number = "A-1", Total = 30.5m });
        var second = provider.Insert(new ShopOrder { Number = "b-2", Total = 4m });
        provider.Insert(new ShopLine { Product = "Lamp", Quantity = 2, OrderId = first.Id });
        var chair = provider.Insert(new ShopLine { Product = "Chair", Quantity = 1, OrderId = first.Id });
        provider.Insert(new ShopLine { Product = "Desk", Quantity = 1, OrderId = second.Id });

        // Updating a line through its key leaves the order alone.
        chair.Order = null;
        chair.Quantity = 4;
        provider.Update(chair);
        Assert.Equal("A-1", provider.Fetch<ShopOrder>(first.Id).Number);

        var lines = RecordSource<ShopLine>();
        var byOrder = new QueryModel
        {
            Source = lines.Name,
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "orderId", Operator = FilterOperator.Equals, Value = first.Id.ToHexString() }] },
            Sort = [new QuerySort("Quantity", Descending: true)]
        };
        Assert.Equal(["Chair", "Lamp"], provider.Find<ShopLine>(q => LinqTranslator.Apply(q, byOrder, lines).ToList()).Select(l => l.Product));

        // Text ignores case; nested groups; paging.
        var orders = RecordSource<ShopOrder>();
        var text = new QueryModel
        {
            Source = orders.Name,
            Filter = new FilterGroup
            {
                Logic = FilterLogic.Or,
                Children =
                [
                    new FilterCondition { Field = "Number", Operator = FilterOperator.StartsWith, Value = "a-" },
                    new FilterGroup { Children = [new FilterCondition { Field = "Number", Operator = FilterOperator.Contains, Value = "B" }] }
                ]
            },
            Sort = [new QuerySort("Number")],
            Skip = 1,
            Take = 1
        };
        Assert.Equal(["b-2"], provider.Find<ShopOrder>(q => LinqTranslator.Apply(q, text, orders).ToList()).Select(o => o.Number));
        Assert.Equal(2, provider.Find<ShopOrder>(q => LinqTranslator.Where(q, text, orders).ToList()).Count());
        Assert.Throws<QueryException>(() => LinqTranslator.Apply(Enumerable.Empty<ShopOrder>().AsQueryable(),
            new QueryModel { Source = orders.Name, Sort = [new QuerySort("Missing")] }, orders));
    }

    [Fact]
    public void JoinedQueries_RunOnSqlite()
    {
        var host = NewHost();
        var factory = host.Services.GetRequiredService<SqliteDataSourceFactory>();
        using var db = factory.OpenDataSource<SqliteShopDb>();
        db.Database.ExecuteSqlRaw(SqliteDataSourceBuilder<SqliteShopDb>.MakeIdempotent(db.Database.GenerateCreateScript()));
        var provider = new SqliteShopProvider(host.Services.GetRequiredService<ILogger<SqliteShopProvider>>(), factory);
        var first = provider.Insert(new ShopOrder { Number = "A-1", Total = 30.5m });
        var second = provider.Insert(new ShopOrder { Number = "b-2", Total = 4m });
        provider.Insert(new ShopOrder { Number = "c-3", Total = 9m });
        provider.Insert(new ShopLine { Product = "Lamp", Quantity = 2, OrderId = first.Id });
        provider.Insert(new ShopLine { Product = "Chair", Quantity = 1, OrderId = first.Id });
        provider.Insert(new ShopLine { Product = "Desk", Quantity = 1, OrderId = second.Id });
        QuerySource[] sources = [StoredSource<ShopOrder>(db), StoredSource<ShopLine>(db)];

        // The many side, kept where there's no line: c-3 has none.
        var totals = Rows(db, QueryTranslator.Translate(new QueryModel
        {
            Source = nameof(ShopOrder),
            Joins = [new QueryJoin { Name = "Lines", Source = nameof(ShopLine), Kind = JoinKind.Left, On = [new JoinMatch("Id", "OrderId")] }],
            GroupBy = [new QueryGroup("Number")],
            Aggregates = [new QueryAggregate(AggregateFunction.Sum, "Lines.Quantity"), new QueryAggregate(AggregateFunction.Count, "Lines.Id", "Lines")],
            Sort = [new QuerySort("Number")]
        }, sources, QueryDialect.Sqlite));
        Assert.Equal(["A-1|3|2", "b-2|1|1", "c-3||0"], totals);

        // From the lines: their order, matched by its key, filtered on the order's decimal total.
        var lines = Rows(db, QueryTranslator.Translate(new QueryModel
        {
            Source = nameof(ShopLine),
            Joins = [new QueryJoin { Name = "Order", Source = nameof(ShopOrder), On = [new JoinMatch("OrderId", "Id")] }],
            Columns = ["Product", "Order.Number"],
            Filter = new FilterGroup { Children = [new FilterCondition { Field = "Order.Total", Operator = FilterOperator.GreaterThan, Value = "5" }] },
            Sort = [new QuerySort("Product")]
        }, sources, QueryDialect.Sqlite));
        Assert.Equal(["Chair|A-1", "Lamp|A-1"], lines);
    }

    /// <summary>A record type's table and simple columns, as EF maps them.</summary>
    private static QuerySource StoredSource<T>(SqliteShopDb db)
    {
        var entity = db.Model.FindEntityType(typeof(T))!;
        var fields = from p in typeof(T).GetProperties()
                     where p.PropertyType == typeof(string) || p.PropertyType == typeof(int) || p.PropertyType == typeof(decimal)
                         || p.PropertyType == typeof(Key)
                     let column = entity.FindProperty(p.Name)?.GetColumnName()
                     where column is not null
                     select new QueryField(p.Name, column, p.PropertyType == typeof(string) ? QueryFieldType.Text
                         : p.PropertyType == typeof(decimal) ? QueryFieldType.Decimal
                         : p.PropertyType == typeof(int) ? QueryFieldType.Integer : QueryFieldType.Key);
        return new QuerySource(typeof(T).Name, entity.GetTableName()!, [.. fields]);
    }

    /// <summary>Runs a translated query's command; each row its values joined by <c>|</c>.</summary>
    private static List<string> Rows(SqliteShopDb db, TranslatedQuery query)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = query.Command!.Select;
        foreach (var parameter in query.Command.Parameters)
            command.Parameters.Add(new SqliteParameter("@" + parameter.Name, parameter.Value ?? DBNull.Value));
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        return rows;
    }

    /// <summary>The record type's simple properties as query fields, under their own names.</summary>
    private static QuerySource RecordSource<T>()
        => new(typeof(T).Name, typeof(T).Name,
        [
            .. typeof(T).GetProperties()
                .Where(p => p.PropertyType == typeof(string) || p.PropertyType == typeof(int) || p.PropertyType == typeof(decimal) || p.PropertyType == typeof(Key))
                .Select(p => new QueryField(p.Name, p.Name, p.PropertyType == typeof(string) ? QueryFieldType.Text
                    : p.PropertyType == typeof(Key) ? QueryFieldType.Key
                    : p.PropertyType == typeof(decimal) ? QueryFieldType.Decimal : QueryFieldType.Integer))
        ]);

    [Theory]
    [InlineData(DataSourceProvider.PgSql, true, true, true)]
    [InlineData(DataSourceProvider.Sqlite, true, true, true)]
    [InlineData(DataSourceProvider.MongoDb, false, false, false)]
    [InlineData(DataSourceProvider.LiteDb, false, true, false)]
    [InlineData(DataSourceProvider.Csv, false, false, false)]
    public void Capabilities_DescribeRelationsAndFacets(DataSourceProvider provider, bool navigations, bool references, bool facets)
        => Assert.Equal((navigations, references, facets),
            (provider.SupportsNavigations(), provider.SupportsReferences(), provider.SupportsColumnFacets()));

    [Fact]
    public void CallerLogTo_CoexistsWithFactoryLoggerFactory()
    {
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var host = new SqliteTestHost();
        _hosts.Add(host);
        var services = new ServiceCollection()
            .AddLogging(b => b.ClearProviders().SetMinimumLevel(LogLevel.Information).AddProvider(host.Log))
            .UseSqliteDataSource<ITestRecord>(host.Settings, o => o.LogTo(lines.Add, LogLevel.Information));
        using var sp = services.BuildServiceProvider();
        Assert.True(sp.GetRequiredService<SqliteDataSourceBuilder<SqliteTestDb>>().CreateDatabase(true).IsSuccess);

        sp.GetRequiredService<SqliteTestProvider>().Insert(new Note { Sequence = 1 });

        Assert.Contains(lines, l => l.Contains("Executed DbCommand"));
        Assert.Contains(host.Log.Entries, e => e.Message.Contains("Executed DbCommand"));
    }

    [Fact]
    public void SharedCache_IsWarned()
    {
        var host = NewHost(s => s.ConnectionString += ";Cache=Shared");
        host.Provider.Insert(new Note { Sequence = 1 });
        Assert.True(host.Log.Contains(LogLevel.Warning, "Cache=Shared"));
    }
}
