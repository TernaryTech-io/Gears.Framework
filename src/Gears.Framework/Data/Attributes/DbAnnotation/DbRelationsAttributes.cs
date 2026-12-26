namespace Gears.Data;

/// <summary>
/// Marks a collection property to be embedded as an array of sub-documents on the
/// parent (MongoDB) or as an EF owned collection, typically table-split into the
/// owner's table (relational providers). Supported by every current provider. The
/// inherited <see cref="DbRelationAttribute.InverseRelation"/> and
/// <see cref="DbRelationAttribute.InverseProperty"/> are ignored by all of them: an
/// owned type has no independent identity, separate collection, or inverse navigation
/// to relate back to - those members only mean something for <see cref="DbHasOneAttribute"/>/
/// <see cref="DbHasManyAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbOwnsManyAttribute : DbRelationAttribute
{ }

/// <summary>
/// Marks a property to be embedded as a sub-document on the parent (MongoDB) or as an
/// EF owned type, typically table-split into the owner's table (relational providers).
/// Supported by every current provider. The inherited
/// <see cref="DbRelationAttribute.InverseRelation"/> and
/// <see cref="DbRelationAttribute.InverseProperty"/> are ignored by all of them: an
/// owned type has no independent identity, separate collection, or inverse navigation
/// to relate back to - those members only mean something for <see cref="DbHasOneAttribute"/>/
/// <see cref="DbHasManyAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbOwnsOneAttribute : DbRelationAttribute
{ }

/// <summary>
/// Marks a reference navigation property to another <see cref="IRecord"/> stored in its
/// own table/collection.
/// Relational providers (MsSql/PgSql/Sqlite): fully supported, configured as a real
/// foreign-key relationship via EF's <c>HasOne</c>/<c>WithOne</c>/<c>WithMany</c>.
/// MongoDB: Is treated the same as <see cref="DbOwnsOneAttribute"/>.
/// For LiteDb, this translates as a DbRef, showing as '{ $id: ..., $ref: "collection" }'
/// in the collection's record.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbHasOneAttribute : DbRelationAttribute
{ }

/// <summary>
/// Marks a collection navigation property to other <see cref="IRecord"/>s stored in
/// their own table/collection.
/// Relational providers (MsSql/PgSql/Sqlite): fully supported, configured as a real
/// foreign-key or many-to-many relationship via EF's
/// <c>HasMany</c>/<c>WithOne</c>/<c>WithMany</c> - unless <see cref="StoreAsCollection"/>
/// is set, in which case the property is instead stored inline via EF's primitive/complex
/// collection support and <see cref="DbRelationAttribute.InverseRelation"/>/
/// <see cref="DbRelationAttribute.InverseProperty"/> are not consulted.
/// MongoDB: Is treated the same as <see cref="DbOwnsManyAttribute"/>
/// if the related data should just be embedded, or a plain scalar id property for a
/// manual reference.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbHasManyAttribute : DbRelationAttribute
{
    private bool _storeAsCollection;

    /// <summary>
    /// When <see langword="true"/>, the collection is stored inline on the owning record
    /// instead of being configured as a relationship.
    /// </summary>
    public bool StoreAsCollection
    {
        get => _storeAsCollection;
        set => _storeAsCollection = value;
    }
}

/// <summary>
/// Base for the attributes describing how a property relates to another type.
/// </summary>
public abstract class DbRelationAttribute : Attribute
{
    private DbRelationType _inverseRelation;
    private string? _inverseProperty;

    /// <summary>
    /// The shape of the relationship. Ignored by the MongoDB provider for
    /// <see cref="DbOwnsOneAttribute"/>/<see cref="DbOwnsManyAttribute"/> (an embedded
    /// sub-document has nothing to relate back to); not read at all for
    /// <see cref="DbHasOneAttribute"/>/<see cref="DbHasManyAttribute"/> under MongoDB,
    /// since those attributes aren't auto-configured there in the first place.
    /// </summary>
    public required DbRelationType InverseRelation
    {
        get => _inverseRelation;
        set => _inverseRelation = value;
    }

    /// <summary>
    /// Whether <see cref="InverseRelation"/> is <see cref="DbRelationType.ToOne"/>.
    /// </summary>
    public bool ToOne => InverseRelation == DbRelationType.ToOne;

    /// <summary>
    /// Whether <see cref="InverseRelation"/> is <see cref="DbRelationType.ToMany"/>.
    /// </summary>
    public bool ToMany => InverseRelation == DbRelationType.ToMany;

    /// <summary>
    /// Whether <see cref="InverseRelation"/> is <see cref="DbRelationType.SingleSided"/>.
    /// </summary>
    public bool SingleSided => InverseRelation == DbRelationType.SingleSided;

    /// <summary>
    /// The name of the inverse navigation property on the related type. Ignored by the
    /// MongoDB provider - see <see cref="InverseRelation"/>.
    /// </summary>
    public string InverseProperty
    {
        get => _inverseProperty ?? string.Empty;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            _inverseProperty = value;
        }
    }

    /// <summary>
    /// Whether a <see cref="InverseProperty"/> has been set.
    /// </summary>
    public bool HasInverseProperty => _inverseProperty != null;

    /// <summary>
    /// The foreign key: the dependent record's property (or properties, separated by commas, for a
    /// composite key) holding the related record's key. On a <see cref="DbHasOneAttribute"/> it's
    /// a property of this record; on a <see cref="DbHasManyAttribute"/>, of the related one.
    /// When it isn't set, EF's conventions find it (<c>CustomerId</c> for <c>Customer</c>).
    /// Needed for existing databases whose foreign keys are named otherwise (<c>cust_no</c>).
    /// Not used for owned types or many-to-many relationships.
    /// </summary>
    public string? ForeignKey { get; set; }

    /// <summary><see cref="ForeignKey"/> as property names; empty when it isn't set.</summary>
    public string[] ForeignKeyProperties
        => string.IsNullOrWhiteSpace(ForeignKey) ? [] : ForeignKey.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>
/// The shape of the inverse side of a relationship.
/// </summary>
public enum DbRelationType
{
    /// <summary>The related type has a collection navigation back to this type.</summary>
    ToMany,
    /// <summary>The related type has a reference navigation back to this type.</summary>
    ToOne,
    /// <summary>The related type has no navigation back to this type.</summary>
    SingleSided
}
