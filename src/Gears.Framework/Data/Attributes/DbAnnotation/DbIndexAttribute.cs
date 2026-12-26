using System.Diagnostics.CodeAnalysis;

namespace Gears.Data;

/// <summary>
/// Indicates a property or field has an index. Specify a <see cref="GroupId"/> to combine
/// multiple properties into a single composite index. When grouping, only specify options
/// like <see cref="Name"/>, <see cref="Unique"/>, <see cref="IsDecendng"/> or
/// <see cref="FilterSql"/> on one instance of the attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public class DbIndexAttribute : Attribute
{
    private bool _unique;
    private bool _isdecending;
    private string? _name;
    private long _groupId = -1;
    private string? _sql;

    /// <summary>
    /// Initializes a new instance of the <see cref="DbIndexAttribute"/> class.
    /// </summary>
    public DbIndexAttribute()
    {
    }

    /// <summary>
    /// Groups properties into one composite index; every property sharing a group id is part of
    /// the same index. <c>-1</c> (the default) means the property is indexed on its own.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long GroupId
    {
        get => _groupId;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _groupId = value;
        }
    }

    /// <summary>
    /// A SQL predicate for a filtered/partial index. Relational-only: filtered indexes
    /// aren't a concept the MongoDB provider's auto-builder applies, so this is ignored
    /// there (MongoDB does support partial indexes, but only via the driver's own
    /// <c>CreateIndexOptions</c>, which isn't wired up through this attribute).
    /// </summary>
    public string FilterSql
    {
        get => _sql ?? string.Empty;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            _sql = value;
        }
    }

    /// <summary>
    /// An explicit name for the index. Not currently applied by the MongoDB provider's
    /// auto-builder (which lets the index be named by convention).
    /// </summary>
    [DisallowNull]
    public string Name
    {
        get => _name ?? string.Empty;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            _name = value;
        }
    }

    /// <summary>
    /// Whether the index is sorted in descending order.
    /// </summary>
    public bool IsDecendng
    {
        get => _isdecending;
        set => _isdecending = value;
    }

    /// <summary>
    /// Whether the index enforces uniqueness.
    /// </summary>
    public bool Unique
    {
        get => _unique;
        set => _unique = value;
    }

    /// <summary>
    /// Whether a <see cref="FilterSql"/> predicate has been set.
    /// </summary>
    public bool IsFiltered => _sql != null;
}
