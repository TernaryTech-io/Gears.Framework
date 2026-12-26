using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;

namespace Gears.Data;

/// <summary>
/// Configures the column (or document element) a property or field is mapped to.
/// <para>
/// MongoDB and LiteDB: <see cref="Name"/> is honored and maps to the BSON element name, on a
/// record's properties and on the properties of the types it embeds. <see cref="Order"/> is
/// relational-only. <see cref="TypeName"/> is too, except <see cref="ObjectId"/>: a
/// <see cref="string"/> property stored as an <c>ObjectId</c> (its 24 hex digits).
/// </para>
/// </summary>
/// <remarks>
/// Mirrors <see cref="ColumnAttribute"/> so record types don't need a direct dependency on
/// <c>System.ComponentModel.DataAnnotations</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbColumnAttribute : Attribute
{
    private int _order = -1;
    private int _precision = -1;
    private int _scale = -1;
    private string? _typeName;

    /// <summary>
    /// Initializes a new instance of the <see cref="DbColumnAttribute"/> class.
    /// </summary>
    public DbColumnAttribute()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DbColumnAttribute"/> class.
    /// </summary>
    /// <param name="name">The name of the column the property is mapped to.</param>
    public DbColumnAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DbColumnAttribute"/> class.
    /// </summary>
    /// <param name="order">The zero-based order of the column the property is mapped to.</param>
    public DbColumnAttribute(int order)
    {
        _order = order;
    }

    /// <summary>
    /// The name of the column the property is mapped to.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// The zero-based order of the column the property is mapped to. <c>-1</c> when not set.
    /// </summary>
    public int Order
    {
        get => _order;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _order = value;
        }
    }

    /// <summary>
    /// The total number of digits stored, for decimal (and date/time) columns. <c>-1</c> when not
    /// set. Relational providers only; ignored by MongoDB and LiteDB.
    /// </summary>
    public int Precision
    {
        get => _precision;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _precision = value;
        }
    }

    /// <summary>
    /// The number of digits after the decimal point. <c>-1</c> when not set. Applies only with
    /// <see cref="Precision"/>; relational providers only.
    /// </summary>
    public int Scale
    {
        get => _scale;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _scale = value;
        }
    }

    /// <summary>
    /// <see cref="TypeName"/> for a <see cref="string"/> property that MongoDB or LiteDB stores as an
    /// <c>ObjectId</c>: the property holds its 24 hex digits. A key with it is made on insert
    /// unless its <see cref="KeyAttribute.Generated"/> is <see cref="KeyGeneration.None"/>.
    /// </summary>
    public const string ObjectId = "objectId";

    /// <summary>Whether <see cref="TypeName"/> is <see cref="ObjectId"/>.</summary>
    public bool IsObjectId => string.Equals(_typeName, ObjectId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The database provider specific data type of the column the property is mapped to.
    /// </summary>
    [DisallowNull]
    public string? TypeName
    {
        get => _typeName;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _typeName = value;
        }
    }
}
