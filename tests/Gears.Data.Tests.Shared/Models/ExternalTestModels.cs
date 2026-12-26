using System.ComponentModel.DataAnnotations;

namespace Gears.Data.Tests;

// Models for tables Gears.Data doesn't own: each provider host makes them with its own SQL
// (ProviderTestHost.ExternalTables), the way an existing database would have them, and the
// models read and write them as ExternalRecords. Column names are the tables' own (snake_case),
// and the "crm" schema applies where the provider has schemas.

/// <summary>The record interface of the external test models.</summary>
public interface IExternalTestRecord : IRecord
{
}

/// <summary>A table with an identity key the database makes.</summary>
[DbTable("crm_customers", Schema = "crm")]
public class CrmCustomer : ExternalRecord, IExternalTestRecord
{
    [Key(Generated = KeyGeneration.Database)]
    [DbColumn("customer_id")]
    public int CustomerId { get; set; }

    [Required, MaxLength(100)]
    [DbColumn("full_name")]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(200)]
    [DbColumn("email")]
    public string? Email { get; set; }

    [DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(CrmOrderLine.Customer), ForeignKey = nameof(CrmOrderLine.CustomerRef))]
    public List<CrmOrderLine> Lines { get; set; } = [];
}

/// <summary>A table keyed by text the application gives (a country code).</summary>
[DbTable("crm_countries", Schema = "crm")]
public class CrmCountry : ExternalRecord, IExternalTestRecord
{
    [Key, MaxLength(2)]
    [DbColumn("code")]
    public string Code { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    [DbColumn("name")]
    public string Name { get; set; } = string.Empty;
}

/// <summary>A table keyed by a Guid, made by EF on insert.</summary>
[DbTable("crm_tags", Schema = "crm")]
public class CrmTag : ExternalRecord, IExternalTestRecord
{
    [Key]
    [DbColumn("tag_id")]
    public Guid TagId { get; set; }

    [Required, MaxLength(100)]
    [DbColumn("label")]
    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// A table with a composite key (order number, line number) and a foreign key whose name EF's
/// conventions wouldn't find (<c>cust</c>, mapped as <see cref="CustomerRef"/>).
/// </summary>
[DbTable("crm_order_lines", Schema = "crm")]
public class CrmOrderLine : ExternalRecord, IExternalTestRecord
{
    [Key(Order = 0, Generated = KeyGeneration.None)]
    [DbColumn("order_no")]
    public int OrderNo { get; set; }

    [Key(Order = 1, Generated = KeyGeneration.None)]
    [DbColumn("line_no")]
    public int LineNo { get; set; }

    [DbColumn("cust")]
    public int CustomerRef { get; set; }

    [DbColumn("qty")]
    public int Quantity { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(CrmCustomer.Lines), ForeignKey = nameof(CustomerRef))]
    public CrmCustomer? Customer { get; set; }
}

/// <summary>A view: no key, so it's only read.</summary>
[DbTable("crm_customer_names", Schema = "crm")]
public class CrmCustomerName : ExternalRecord, IExternalTestRecord
{
    [DbColumn("customer_id")]
    public int CustomerId { get; set; }

    [DbColumn("full_name")]
    public string FullName { get; set; } = string.Empty;
}
