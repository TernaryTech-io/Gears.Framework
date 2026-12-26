namespace Gears.Data.Tests;

/// <summary>
/// Document collections Gears.Data doesn't own (MongoDB, LiteDB), read and written as
/// <see cref="ExternalRecord"/>s: the host writes documents the way another application would
/// (<see cref="ProviderTestHost.InsertDocument"/>) and reads them back below Gears.Data
/// (<see cref="ProviderTestHost.Document"/>), and the external data source works on them in
/// <see cref="DataSourceMode.ExistingDatabase"/> mode.
/// </summary>
public abstract class ExternalDocumentTestsBase : ProviderSuite
{
    private IDataSourceProvider<IExternalDocumentRecord, Key> Documents()
    {
        Assert.SkipUnless(Host.DocumentProvider is not null, "The provider has no external document data source in its test host.");
        return Host.DocumentProvider!;
    }

    private static ShopOrder NewOrder() => new()
    {
        OrderNo = 1001,
        Customer = "Ada",
        Total = 12.50m,
        ShipTo = new ShopAddress { Street = "1 Analytical Way", City = "London" },
        Lines = [new ShopLine { Sku = "ENG-1", Quantity = 2 }, new ShopLine { Sku = "CARD-9", Quantity = 40 }],
        Tags = ["rush", "gift"]
    };

    [Fact]
    public void An_ObjectId_key_is_made_on_insert_and_held_as_text()
    {
        var provider = Documents();
        var order = provider.Insert(NewOrder());
        Assert.Matches("^[0-9a-f]{24}$", order.OrderId);
        Assert.Equal(Key.Of(order.OrderId), order.Id);

        // Stored as another application would have it: an ObjectId _id, and the documents' own names.
        var stored = Host.Document("shop_orders", $$"""{"$oid":"{{order.OrderId}}"}""");
        Assert.Equal($"ObjectId:{order.OrderId}", stored["_id"]);
        Assert.Equal("Int32:1001", stored["order_no"]);
        Assert.Equal("String:London", stored["ship_to.city"]);
        Assert.Equal("String:CARD-9", stored["lines.1.sku"]);
        Assert.Equal("Int32:40", stored["lines.1.qty"]);
        Assert.Equal("String:gift", stored["tags.1"]);

        var fetched = provider.Fetch<ShopOrder>(Key.Of(order.OrderId));
        Assert.Equal("Ada", fetched.Customer);
        Assert.Equal(12.50m, fetched.Total);
        Assert.Equal("London", fetched.ShipTo!.City);
        Assert.Equal(["ENG-1:2", "CARD-9:40"], fetched.Lines.Select(l => $"{l.Sku}:{l.Quantity}"));
        Assert.Equal(["rush", "gift"], fetched.Tags);

        provider.Delete<ShopOrder>(order.Id);
        Assert.Throws<RecordNotFoundException>(() => provider.Fetch<ShopOrder>(order.Id));
    }

    [Fact]
    public void A_document_written_elsewhere_is_read_and_updated_keeping_what_the_model_doesnt_map()
    {
        var provider = Documents();
        const string id = "65a1b2c3d4e5f60718293a4b";
        Host.InsertDocument("shop_orders", $$"""
            { "_id": {"$oid":"{{id}}"}, "order_no": 7, "customer": "Grace", "total": {"$numberDecimal":"99.95"},
              "ship_to": { "street": "2 Compiler Rd", "city": "Arlington", "zip": "22201" },
              "lines": [ { "sku": "COBOL", "qty": 1 } ], "tags": [], "legacy": "keep me" }
            """);

        var order = provider.Fetch<ShopOrder>(Key.Of(id));
        Assert.Equal(7, order.OrderNo);
        Assert.Equal(99.95m, order.Total);
        Assert.Equal("Arlington", order.ShipTo!.City);
        Assert.Equal("COBOL", Assert.Single(order.Lines).Sku);

        order.Customer = null;
        order.ShipTo.City = "Washington";
        order.Lines.Add(new ShopLine { Sku = "NANO", Quantity = 3 });
        provider.Update(order);

        var stored = Host.Document("shop_orders", $$"""{"$oid":"{{id}}"}""");
        // What the model maps is written; what it doesn't is kept.
        Assert.Equal("String:keep me", stored["legacy"]);
        if (Host.KeepsUnmappedEmbeddedFields)
            Assert.Equal("String:22201", stored["ship_to.zip"]);
        Assert.Equal("String:Washington", stored["ship_to.city"]);
        Assert.True(!stored.TryGetValue("customer", out var customer) || customer == "Null:", $"customer is {customer}");
        Assert.Equal("String:NANO", stored["lines.1.sku"]);
        // An embedded line is only its own fields.
        Assert.Equal(["lines.0.qty", "lines.0.sku"], stored.Keys.Where(k => k.StartsWith("lines.0.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("Washington", provider.Fetch<ShopOrder>(Key.Of(id)).ShipTo!.City);
    }

    [Fact]
    public void A_text_key_is_the_applications_and_upsert_finds_it()
    {
        var provider = Documents();
        provider.Insert(new ShopCountry { Code = "NZ", Name = "New Zealand" });
        Assert.Equal("String:New Zealand", Host.Document("shop_countries", "\"NZ\"")["name"]);

        provider.Upsert(new ShopCountry { Code = "NZ", Name = "Aotearoa New Zealand" });
        provider.Upsert(new ShopCountry { Code = "AU", Name = "Australia" });
        var countries = provider.Find<ShopCountry>(q => q.ToList()).OrderBy(c => c.Code).ToList();
        Assert.Equal(["AU:Australia", "NZ:Aotearoa New Zealand"], countries.Select(c => $"{c.Code}:{c.Name}"));
    }

    [Fact]
    public void A_whole_number_key_the_application_gives()
    {
        var provider = Documents();
        provider.Insert(new ShopCounter { Number = 42, Label = "answer" });
        Assert.Equal("Int32:42", Host.Document("shop_counters", "42")["_id"]);
        Assert.Equal("answer", provider.Fetch<ShopCounter>(Key.Of(42)).Label);
        Assert.Throws<RecordNotFoundException>(() => provider.Fetch<ShopCounter>(Key.Of(43)));
        provider.Delete<ShopCounter>(Key.Of(42));
        Assert.Throws<RecordNotFoundException>(() => provider.Fetch<ShopCounter>(Key.Of(42)));
    }

    [Fact]
    public void Updating_a_document_that_isnt_there_fails()
    {
        var provider = Documents();
        Assert.ThrowsAny<Exception>(() => provider.Update(new ShopCountry { Code = "XX", Name = "Nowhere" }));
    }
}
