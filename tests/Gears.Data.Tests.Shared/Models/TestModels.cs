namespace Gears.Data.Tests;

// Test models covering every auto-configuration feature. Each provider's test project defines
// a data source and provider for ITestRecord; these types are discovered from this (compiled-in)
// assembly. Relationship declarations follow the attribute docs: InverseRelation describes the
// *other* side of the relationship.

/// <summary>The record interface every shared test model implements.</summary>
public interface ITestRecord : IRecord
{
}

/// <summary>Loyalty tier, stored as a string via <see cref="DbHasConversionAttribute{T}"/>.</summary>
public enum CustomerTier
{
    Standard,
    Silver,
    Gold
}

public enum OrderStatus
{
    Draft,
    Placed,
    Shipped,
    Cancelled
}

/// <summary>
/// One side of a one-to-many (Customer 1─* Order), with an explicit column name, a unique index,
/// a converted enum, an ignored computed property and an optional extra <see cref="Key"/>.
/// </summary>
[DbTable("customers")]
public class Customer : RecordBase, ITestRecord
{
    [DbColumn("customer_name")]
    public string Name { get; set; } = string.Empty;

    [DbIndex(Unique = true, Name = "ux_customers_email")]
    public string Email { get; set; } = string.Empty;

    [DbHasConversion<string>]
    public CustomerTier Tier { get; set; } = CustomerTier.Standard;

    /// <summary>A reference to a record in another system, stored as a 12-byte key.</summary>
    public Key? ExternalRef { get; set; }

    [DbIgnore]
    public string DisplayName => $"{Name} <{Email}>";

    [DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(Order.Customer))]
    public List<Order> Orders { get; set; } = [];
}

/// <summary>
/// The many side of Customer─Order and the one side of Order─OrderLine (a required, cascading
/// relationship), with a named composite index.
/// </summary>
[DbTable("orders")]
public class Order : RecordBase, ITestRecord
{
    [DbIndex(GroupId = 1, Name = "ix_orders_status_placed")]
    public OrderStatus Status { get; set; } = OrderStatus.Draft;

    [DbIndex(GroupId = 1, Name = "ix_orders_status_placed")]
    public DateTime PlacedOn { get; set; } = DateTime.UtcNow;

    public decimal Total { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(Customer.Orders))]
    public Customer? Customer { get; set; }

    [DbHasMany(InverseRelation = DbRelationType.ToOne, InverseProperty = nameof(OrderLine.Order))]
    public List<OrderLine> Lines { get; set; } = [];
}

/// <summary>The many side of a required relationship: deleting the order deletes its lines.</summary>
[DbTable("order_lines")]
public class OrderLine : RecordBase, ITestRecord
{
    public string Sku { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(Order.Lines))]
    public Order Order { get; set; } = null!;
}

/// <summary>One side of a many-to-many (Student *─* Course).</summary>
[DbTable("students")]
public class Student : RecordBase, ITestRecord
{
    public string Name { get; set; } = string.Empty;

    [DbHasMany(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(Course.Students))]
    public List<Course> Courses { get; set; } = [];
}

/// <summary>The other side of the many-to-many, with a unique code.</summary>
[DbTable("courses")]
public class Course : RecordBase, ITestRecord
{
    [DbIndex(Unique = true)]
    public string Code { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    [DbHasMany(InverseRelation = DbRelationType.ToMany, InverseProperty = nameof(Student.Courses))]
    public List<Student> Students { get; set; } = [];
}

/// <summary>Owned types: one owned reference and one owned collection (plus inline tags on net10.0).</summary>
[DbTable("people")]
public class Person : RecordBase, ITestRecord
{
    public string Name { get; set; } = string.Empty;

    [DbOwnsOne(InverseRelation = DbRelationType.SingleSided)]
    public Address HomeAddress { get; set; } = new();

    [DbOwnsMany(InverseRelation = DbRelationType.SingleSided)]
    public List<PhoneNumber> Phones { get; set; } = [];

#if NET10_0_OR_GREATER
    [DbHasMany(InverseRelation = DbRelationType.SingleSided, StoreAsCollection = true)]
    public List<string> Tags { get; set; } = [];
#endif
}

/// <summary>An owned value (not a record): table-split into its owner's table.</summary>
public class Address
{
    public string Street { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
}

/// <summary>An owned collection element.</summary>
public class PhoneNumber
{
    public string Kind { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
}

/// <summary>A flat record with no relationships, for bulk CRUD and performance tests.</summary>
/// <summary>A record with File properties (File-Storage-Plan S5): each names a file in the catalog, as JSON with its id or by the id alone.</summary>
[DbTable("claims")]
public class Claim : RecordBase, ITestRecord
{
    public string Title { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.DataType(System.ComponentModel.DataAnnotations.DataType.Upload)]
    public string? Scan { get; set; }

    [System.ComponentModel.DataAnnotations.DataType(System.ComponentModel.DataAnnotations.DataType.Upload)]
    public string? Photo { get; set; }
}

/// <summary>A file type (File-Storage-Plan S5): one record per file, keyed by the file's id.</summary>
[DbTable("contracts"), DbFileType]
public class Contract : RecordBase, ITestRecord
{
    public string? Counterparty { get; set; }

    public decimal? Value { get; set; }
}

[DbTable("notes")]
public class Note : RecordBase, ITestRecord
{
    [DbIndex]
    public int Sequence { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTime CreatedOn { get; set; } = DateTime.UtcNow;
}
