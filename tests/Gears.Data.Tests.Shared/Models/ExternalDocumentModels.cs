namespace Gears.Data.Tests;

// Models for document collections Gears.Data doesn't own (MongoDB, LiteDB): each host writes
// documents the way another application would (ProviderTestHost.InsertDocument), and the models
// read and write them as ExternalRecords. Field names are the documents' own (snake_case), in the
// documents they embed too.

/// <summary>The record interface of the external document models.</summary>
public interface IExternalDocumentRecord : IRecord
{
}

/// <summary>An order, keyed by an ObjectId held as text, with an embedded address and lines.</summary>
[DbTable("shop_orders")]
public class ShopOrder : ExternalRecord, IExternalDocumentRecord
{
    [Key(Generated = KeyGeneration.Database)]
    [DbColumn("_id", TypeName = DbColumnAttribute.ObjectId)]
    public string OrderId { get; set; } = string.Empty;

    [DbColumn("order_no")]
    public int OrderNo { get; set; }

    [DbColumn("customer")]
    public string? Customer { get; set; }

    [DbColumn("total")]
    public decimal Total { get; set; }

    [DbOwnsOne(InverseRelation = DbRelationType.SingleSided)]
    [DbColumn("ship_to")]
    public ShopAddress? ShipTo { get; set; }

    [DbOwnsMany(InverseRelation = DbRelationType.SingleSided)]
    [DbColumn("lines")]
    public List<ShopLine> Lines { get; set; } = [];

    [DbColumn("tags")]
    public List<string> Tags { get; set; } = [];
}

/// <summary>An order's address, embedded in it.</summary>
public class ShopAddress
{
    [DbColumn("street")]
    public string? Street { get; set; }

    [DbColumn("city")]
    public string? City { get; set; }
}

/// <summary>An order's line, embedded in its array.</summary>
public class ShopLine
{
    [DbColumn("sku")]
    public string Sku { get; set; } = string.Empty;

    [DbColumn("qty")]
    public int Quantity { get; set; }
}

/// <summary>A collection keyed by text the application gives (a country code).</summary>
[DbTable("shop_countries")]
public class ShopCountry : ExternalRecord, IExternalDocumentRecord
{
    [Key(Generated = KeyGeneration.None)]
    [DbColumn("_id")]
    public string Code { get; set; } = string.Empty;

    [DbColumn("name")]
    public string Name { get; set; } = string.Empty;
}

/// <summary>A collection keyed by a whole number the application gives.</summary>
[DbTable("shop_counters")]
public class ShopCounter : ExternalRecord, IExternalDocumentRecord
{
    [Key(Generated = KeyGeneration.None)]
    [DbColumn("_id")]
    public int Number { get; set; }

    [DbColumn("label")]
    public string Label { get; set; } = string.Empty;
}
