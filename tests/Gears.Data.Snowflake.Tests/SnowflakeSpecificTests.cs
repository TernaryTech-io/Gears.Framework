using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gears.Data.Snowflake.Tests;

public class SnowflakeSpecificTests
{
    [Fact]
    public void Capabilities_Describe_PerformanceTable_Limitations()
    {
        Assert.True(DataSourceProvider.Snowflake.SupportsSchemas());
        Assert.Equal("PUBLIC", DataSourceProvider.Snowflake.DefaultSchema());
        Assert.True(DataSourceProvider.Snowflake.SupportsNavigations());
        Assert.True(DataSourceProvider.Snowflake.SupportsColumnFacets());
        Assert.False(DataSourceProvider.Snowflake.SupportsIndexes());
    }

    [Fact]
    public void Model_Maps_Keys_And_Numeric_Concurrency()
    {
        using var db = NewDataSource();
        var model = db.Model;
        var customer = model.FindEntityType(typeof(Customer))!;
        var id = customer.FindProperty(nameof(Customer.Id))!;
        var timestamp = customer.FindProperty(nameof(Customer.TimeStamp))!;
        var version = customer.FindProperty(nameof(Customer.Version))!;

        Assert.Equal("BINARY(12)", id.GetColumnType(), ignoreCase: true);
        Assert.Equal("NUMBER(38,0)", timestamp.GetColumnType(), ignoreCase: true);
        Assert.True(timestamp.IsConcurrencyToken);
        Assert.NotNull(version.GetValueConverter());
        Assert.DoesNotContain(
            customer.GetIndexes(),
            index => index.Properties.Select(p => p.Name).SequenceEqual([nameof(Customer.Email)]));
    }

    [Fact]
    public void CreateScript_Has_No_CreateIndex_Statement()
    {
        using var db = NewDataSource();

        var script = db.Database.GenerateCreateScript();

        Assert.DoesNotContain("CREATE INDEX", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Provider_FileStore_Is_Unsupported()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .UseSnowflakeDataSource<ITestRecord>(
                FakeSettings(),
                _ => { });
        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<SnowflakeTestProvider>();

        Assert.Throws<NotSupportedException>(() => { _ = service.OpenFileStore(); });
    }

    [Fact]
    public void CreateScript_Uses_Snowflake_Types_And_The_Default_Schema()
    {
        using var db = NewDataSource();

        var script = db.Database.GenerateCreateScript();

        Assert.Contains("BINARY(12)", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NUMBER(38,0)", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"PUBLIC\".\"customers\"", script);
    }

    [Fact]
    public void DateTime_Is_A_Timestamp_Without_Time_Zone()
    {
        // Gears.Data.Query's Snowflake date groups rely on this: TO_CHAR without a conversion.
        using var db = NewDataSource();
        var placedOn = db.Model.FindEntityType(typeof(Order))!.FindProperty(nameof(Order.PlacedOn))!;

        Assert.StartsWith("TIMESTAMP_NTZ", placedOn.GetColumnType(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ignored_Indexes_Are_Logged_Once_Each_By_Name()
    {
        using var log = new TestLog();
        // EF caches a context type's model; a fresh service provider builds (and logs) it again.
        using var db = NewDataSource(log.CreateLogger("Snowflake"), freshModel: true);
        _ = db.Model;

        var warnings = log.At(Microsoft.Extensions.Logging.LogLevel.Warning).Select(e => e.Message).ToList();
        Assert.Single(warnings, w => w.Contains("ux_customers_email") && w.Contains("(Email)"));
        Assert.Single(warnings, w => w.Contains("ix_orders_status_placed") && w.Contains("(Status, PlacedOn)"));
        Assert.Contains(warnings, w => w.Contains("Note:") && w.Contains("(unnamed)") && w.Contains("(Sequence)"));
    }

    [Fact]
    public void Concurrency_Token_Starts_At_One_And_Increments_On_Update()
    {
        using var db = NewDataSource();
        var added = new Note { Text = "new" };
        db.Add(added);
        var existing = new Note { Id = Key.NewKey(), Text = "old", TimeStamp = 5L };
        db.Attach(existing).State = EntityState.Modified;

        db.StampTimestamps();

        Assert.Equal(1L, added.TimeStamp);
        Assert.Equal(6L, existing.TimeStamp);
        // Dispose would save the pending changes, which needs an account.
        db.ChangeTracker.Clear();
    }

    [Fact]
    public void Record_Interfaces_Keep_Their_Own_Settings()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .UseSnowflakeDataSource<ITestRecord>(FakeSettings("SHOP"), _ => { })
            .UseSnowflakeDataSource<IExternalTestRecord>(FakeSettings("CRM"), _ => { });
        using var provider = services.BuildServiceProvider();

        using var shop = provider.GetRequiredService<SnowflakeTestProvider>().OpenDataSource();
        using var crm = provider.GetRequiredService<SnowflakeExternalProvider>().OpenDataSource();

        Assert.Contains("db=SHOP", shop.GetConnectionString());
        Assert.Contains("db=CRM", crm.GetConnectionString());
    }

    private static SnowflakeTestDb NewDataSource(Microsoft.Extensions.Logging.ILogger? logger = null, bool freshModel = false)
    {
        var options = new DbContextOptionsBuilder();
        SnowflakeBuilderExtensions.ApplyDefaults(FakeSettings(), options);
        if (freshModel)
            options.EnableServiceProviderCaching(false);
        return new SnowflakeTestDb(FakeSettings(), options.Options, logger ?? NullLogger.Instance);
    }

    private static DatabaseSettings FakeSettings(string database = "TEST") => new()
    {
        Provider = DataSourceProvider.Snowflake,
        ConnectionString =
            $"account=test;user=test;authenticator=externalbrowser;db={database};schema=PUBLIC;warehouse=TEST",
        AutoConfigure = true
    };
}
