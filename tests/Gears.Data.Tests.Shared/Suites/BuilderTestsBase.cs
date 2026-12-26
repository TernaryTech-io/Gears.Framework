using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// Builder behavior every provider must honor: create, drop-and-recreate, delete, protection
/// settings, and two data sources (records + file store) sharing one store.
/// </summary>
public abstract class BuilderTestsBase : ProviderSuite
{
    [Fact]
    public void CreateDatabase_CreatesStoreAndTables()
    {
        var host = NewHost(createDatabase: false);
        Assert.True(host.Builder.CreateDatabase(true).IsSuccess);
        Assert.True(host.StoreExists);
        Assert.True(host.Builder.TestConnection());

        var note = host.Provider.Insert(new Note { Sequence = 1, Text = "created" });
        Assert.Equal("created", host.Provider.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void CreateDatabase_WithDrop_RemovesExistingData()
    {
        // Regression: the drop used to fail silently, so re-inserting the same unique
        // values on the next run threw duplicate-key errors.
        Host.Provider.Insert(new Customer { Name = "Ada", Email = "ada@example.com" });

        Assert.True(Host.Builder.CreateDatabase(true).IsSuccess);
        Assert.True(Host.FileStoreBuilder?.CreateDatabase(false).IsSuccess ?? true);

        Assert.Empty(Host.Provider.Find<Customer>(q => q.ToList()));
        Host.Provider.Insert(new Customer { Name = "Ada", Email = "ada@example.com" });
        Assert.Single(Host.Provider.Find<Customer>(q => q.ToList()));
    }

    [Fact]
    public void CreateDatabase_WithoutDrop_KeepsExistingData()
    {
        Host.Provider.Insert(new Note { Sequence = 7, Text = "keep me" });

        Assert.True(Host.Builder.CreateDatabase(false).IsSuccess);
        Assert.True(Host.FileStoreBuilder?.CreateDatabase(false).IsSuccess ?? true);

        Assert.Single(Host.Provider.Find<Note>(q => q.Where(n => n.Sequence == 7).ToList()));
    }

    [Fact]
    public void DeleteDatabase_RemovesStore()
    {
        Assert.True(Host.StoreExists);
        Assert.True(Host.Builder.DeleteDatabase().IsSuccess);
        Assert.False(Host.StoreExists);
        Assert.True(Host.Log.Contains(LogLevel.Information, "Deleted"));
    }

    [Fact]
    public void DeleteDatabase_WhenMissing_Succeeds()
    {
        var host = NewHost(createDatabase: false);
        Assert.False(host.StoreExists);
        var result = host.Builder.DeleteDatabase();
        Assert.True(result.IsSuccess, result.ToString());
    }

    [Fact]
    public void DeleteDatabase_WithNeverDelete_IsRefusedAndLogged()
    {
        var host = NewHost(s => s.Protection.NeverDeleteDatabase = true);
        var result = host.Builder.DeleteDatabase();
        Assert.Equal(BuildResultStatus.Refused, result.Status);
        Assert.Equal(403, result.StatusCode);
        Assert.Contains("Refusing", result.Message);
        Assert.True(host.StoreExists);
        Assert.True(host.Log.Contains(LogLevel.Warning, "Refusing"));
    }

    [Fact]
    public void CreateDatabase_WithDrop_AndNeverDelete_DropsTablesInstead()
    {
        var host = NewHost(s => s.Protection.NeverDeleteDatabase = true);
        host.Provider.Insert(new Customer { Name = "Grace", Email = "grace@example.com" });

        Assert.True(host.Builder.CreateDatabase(true).IsSuccess);

        Assert.True(host.StoreExists);
        Assert.Empty(host.Provider.Find<Customer>(q => q.ToList()));
    }

    [Fact]
    public void ExistingDatabase_RefusesEveryDrop()
    {
        Host.Provider.Insert(new Note { Sequence = 1, Text = "existing" });
        var existing = NewHost(s =>
        {
            s.ConnectionString = Host.Settings.ConnectionString;
            s.DatabaseName = Host.Settings.DatabaseName;
            s.UseExistingDatabase();
        }, createDatabase: false);

        Assert.Equal(BuildResultStatus.Refused, existing.Builder.DeleteDatabase().Status);
        Assert.Equal(BuildResultStatus.Refused, existing.Builder.DeleteTables().Status);
        Assert.True(existing.Builder.CreateDatabase(true).IsSuccess);

        Assert.Single(existing.Provider.Find<Note>(q => q.ToList()));
        Assert.True(existing.Log.Contains(LogLevel.Warning, "existing database"));
    }

    [Fact]
    public void SharedStore_FileStoreCreatedFirst_BothWork()
    {
        Assert.SkipUnless(Host.HasFileStore, "The provider has no file store.");
        var host = NewHost(createDatabase: false);
        Assert.True(host.FileStoreBuilder!.CreateDatabase(true).IsSuccess);
        Assert.True(host.Builder.CreateDatabase(false).IsSuccess);

        host.Provider.Insert(new Note { Sequence = 1, Text = "records" });
        var file = host.Provider.Upload(FileRecord.FromStream(new MemoryStream([1, 2, 3]), "shared.bin"));
        Assert.Equal([1, 2, 3], ((MemoryStream)host.Provider.Download(file.Id).Stream!).ToArray());
    }

    [Fact]
    public void DeleteTables_DropsOnlyTheDataSourcesTables()
    {
        Assert.SkipUnless(Host.HasFileStore, "The provider has no file store to survive the drop.");
        var file = Host.Provider.Upload(FileRecord.FromStream(new MemoryStream([9, 8, 7]), "survivor.bin"));
        Host.Provider.Insert(new Note { Sequence = 1, Text = "dropped" });

        Assert.True(Host.Builder.DeleteTables().IsSuccess);

        // A relational store throws for the dropped table; a document store just finds nothing.
        var notes = Record.Exception(() => Assert.Empty(Host.Provider.Find<Note>(q => q.ToList())));
        Assert.False(notes is Xunit.Sdk.XunitException, "Records survived DeleteTables.");
        Assert.Equal([9, 8, 7], ((MemoryStream)Host.Provider.Download(file.Id).Stream!).ToArray());

        Assert.True(Host.Builder.CreateTables().IsSuccess);
        Assert.Empty(Host.Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void GenerateCreateScript_IncludesMappedTables()
    {
        Assert.SkipUnless(Host.GeneratesSql, "The provider's create script isn't SQL.");
        var script = Host.Builder.GenerateCreateScript();
        Assert.Contains("customers", script);
        Assert.Contains("order_lines", script);
        Assert.Contains("customer_name", script);
        Assert.Contains("ux_customers_email", script);
        Assert.Contains("ix_orders_status_placed", script);
        Assert.DoesNotContain(nameof(Customer.DisplayName), script);
    }
}
