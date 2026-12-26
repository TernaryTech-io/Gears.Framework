using Microsoft.EntityFrameworkCore;

namespace Gears.Data.Tests;

/// <summary>
/// Tables Gears.Data doesn't own, read and written as <see cref="ExternalRecord"/>s: the host
/// makes them with its provider's own SQL (an identity key, a text key, a Guid key, a composite
/// key with an unconventionally named foreign key, and a view), and the external data source
/// works on them in <see cref="DataSourceMode.ExistingDatabase"/> mode.
/// </summary>
public abstract class ExternalRecordTestsBase : ProviderSuite
{
    /// <summary>The host, with the external tables made.</summary>
    private ProviderTestHost External()
    {
        Assert.SkipUnless(Host.ExternalProvider is not null, "The provider has no external data source in its test host.");
        foreach (var statement in Host.ExternalTables)
            Host.Execute(statement);
        return Host;
    }

    private static IDataSourceProvider<IExternalTestRecord, Key> Provider(ProviderTestHost host) => host.ExternalProvider!;

    [Fact]
    public void An_identity_key_is_made_by_the_database_and_works_as_the_records_key()
    {
        var host = External();
        var customer = Provider(host).Insert(new CrmCustomer { FullName = "Ada Lovelace", Email = "ada@example.com" });
        Assert.True(customer.CustomerId > 0);
        Assert.Equal(Key.Of(customer.CustomerId), customer.Id);

        var fetched = Provider(host).Fetch<CrmCustomer>(new Key(customer.CustomerId));
        Assert.Equal("Ada Lovelace", fetched.FullName);

        fetched.Email = "ada@lovelace.dev";
        Provider(host).Update(fetched);
        Assert.Equal("ada@lovelace.dev", Provider(host).Fetch<CrmCustomer>(customer.Id).Email);

        Provider(host).Delete<CrmCustomer>(customer.Id);
        Assert.Throws<RecordNotFoundException>(() => Provider(host).Fetch<CrmCustomer>(customer.Id));
    }

    [Fact]
    public void A_text_key_is_the_applications_and_upsert_finds_it()
    {
        var host = External();
        Provider(host).Insert(new CrmCountry { Code = "NZ", Name = "New Zealand" });
        Assert.Equal("New Zealand", Provider(host).Fetch<CrmCountry>(Key.Of("NZ")).Name);

        // An upsert of a record that exists updates it; of one that doesn't, inserts it.
        Provider(host).Upsert(new CrmCountry { Code = "NZ", Name = "Aotearoa New Zealand" });
        Provider(host).Upsert(new CrmCountry { Code = "AU", Name = "Australia" });
        var countries = Provider(host).Find<CrmCountry>(q => q.OrderBy(c => c.Code).ToList()).ToList();
        Assert.Equal(["AU:Australia", "NZ:Aotearoa New Zealand"], countries.Select(c => $"{c.Code}:{c.Name}"));
    }

    [Fact]
    public void A_guid_key_is_made_on_insert()
    {
        var host = External();
        var tag = Provider(host).Insert(new CrmTag { Label = "vip" });
        Assert.NotEqual(Guid.Empty, tag.TagId);
        Assert.Equal("vip", Provider(host).Fetch<CrmTag>(new Key(tag.TagId)).Label);
    }

    [Fact]
    public void A_composite_key_and_a_named_foreign_key()
    {
        var host = External();
        var customer = Provider(host).Insert(new CrmCustomer { FullName = "Alan Turing" });
        Provider(host).Insert(new[]
        {
            new CrmOrderLine { OrderNo = 7, LineNo = 1, CustomerRef = customer.CustomerId, Quantity = 2 },
            new CrmOrderLine { OrderNo = 7, LineNo = 2, CustomerRef = customer.CustomerId, Quantity = 5 }
        });

        var line = Provider(host).Fetch<CrmOrderLine>(Key.Of(7, 2));
        Assert.Equal(5, line.Quantity);
        Assert.Equal(Key.Of(7, 2), line.Id);
        Assert.Throws<ArgumentException>(() => Provider(host).Fetch<CrmOrderLine>(Key.Of(7)));

        if (host.SupportsNavigations)
        {
            var withLines = Provider(host).Find<CrmCustomer>(q => q.Include(c => c.Lines).Single(c => c.CustomerId == customer.CustomerId))!;
            Assert.Equal([1, 2], withLines.Lines.Select(l => l.LineNo).Order());
            var withCustomer = Provider(host).Find<CrmOrderLine>(q => q.Include(l => l.Customer).Single(l => l.OrderNo == 7 && l.LineNo == 1))!;
            Assert.Equal("Alan Turing", withCustomer.Customer!.FullName);
        }

        Provider(host).Delete<CrmOrderLine>(Key.Of(7, 1));
        Assert.Equal([2], Provider(host).Find<CrmOrderLine>(q => q.Select(l => l).ToList()).Select(l => l.LineNo));
    }

    [Fact]
    public void Rows_written_outside_Ternary_Data_are_read()
    {
        var host = External();
        host.Execute($"INSERT INTO {host.ExternalTable("crm_countries")} ({host.ExternalColumn("code")}, {host.ExternalColumn("name")}) VALUES ('SE', 'Sweden')");
        Assert.Equal("Sweden", Provider(host).Fetch<CrmCountry>(Key.Of("SE")).Name);
    }

    [Fact]
    public void A_view_is_read_but_not_written()
    {
        var host = External();
        Provider(host).Insert(new CrmCustomer { FullName = "Grace Hopper" });
        var names = Provider(host).Find<CrmCustomerName>(q => q.ToList()).ToList();
        Assert.Equal(["Grace Hopper"], names.Select(n => n.FullName));

        Assert.Throws<ReadOnlyDataSourceException>(() => Provider(host).Insert(new CrmCustomerName { CustomerId = 9, FullName = "Nobody" }));
        Assert.Throws<ReadOnlyDataSourceException>(() => Provider(host).Fetch<CrmCustomerName>(Key.Of(names[0].CustomerId)));
    }
}
