using System.ComponentModel.DataAnnotations;
using Gears.Code;
using Gears.Data.Types;

namespace Gears.Data.Code;

/// <summary>
/// Adds the attributes Gears.Data and EF Core read to spec properties and records: validation
/// and column facets, display hints, indexes and relations.
/// </summary>
/// <remarks>
/// <see cref="Required"/> adds <c>[Required]</c> (a NOT NULL column, validated). It's unrelated to
/// Gears.Framework's <c>IsRequired</c>, which writes C#'s <c>required</c> modifier.
/// </remarks>
public static class RecordPropertyExtensions
{
    /// <summary><c>[Required]</c>: the column is NOT NULL and the value is validated.</summary>
    public static CodeProperty Required(this CodeProperty property)
    {
        Attribute<RequiredAttribute>(property);
        return property;
    }

    /// <summary><c>[MaxLength(length)]</c> for strings and arrays.</summary>
    public static CodeProperty MaxLength(this CodeProperty property, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        Replace<MaxLengthAttribute>(property).HasPositionalArgument(length);
        return property;
    }

    /// <summary><c>[DbColumn(Precision = precision, Scale = scale)]</c> for decimal columns (relational providers).</summary>
    public static CodeProperty Precision(this CodeProperty property, int precision, int? scale = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(precision);
        var column = Attribute<DbColumnAttribute>(property);
        SetNamed(column, nameof(DbColumnAttribute.Precision), precision);
        if (scale is { } s)
            SetNamed(column, nameof(DbColumnAttribute.Scale), s);
        return property;
    }

    /// <summary><c>[DbColumn("name")]</c>: the column name, verbatim.</summary>
    public static CodeProperty Column(this CodeProperty property, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var column = Attribute<DbColumnAttribute>(property);
        column.Arguments.RemoveAll(a => a.ArgumentFormat == CodeArgumentFormat.ValueLiteral);
        column.HasPositionalArgument(name);
        return property;
    }

    /// <summary>
    /// <c>[DbColumn(TypeName = "type")]</c>: the column's type in the database, verbatim
    /// (<c>nvarchar(100)</c>), as an existing table has it.
    /// </summary>
    public static CodeProperty StoreType(this CodeProperty property, string type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        SetNamed(Attribute<DbColumnAttribute>(property), nameof(DbColumnAttribute.TypeName), type);
        return property;
    }

    /// <summary>
    /// <c>[DbKey(Order = order, Generated = generated)]</c>: one of an <see cref="ExternalRecord"/>'s
    /// key columns, its place in a composite key, and how a new record's value is made. Defaults
    /// are left out. <c>[DbKey]</c> is <c>[Key]</c> under a name DataAnnotations doesn't share.
    /// </summary>
    public static CodeProperty AsKey(this CodeProperty property, int order = 0, KeyGeneration generated = KeyGeneration.Default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(order);
        var key = Replace<DbKeyAttribute>(property);
        if (order > 0)
            key.HasNamedArgument(nameof(KeyAttribute.Order), order);
        if (generated != KeyGeneration.Default)
            key.HasNamedArgument(nameof(KeyAttribute.Generated), generated);
        return property;
    }

    /// <summary>
    /// The relation's foreign key: the record's property (or comma-separated properties) holding
    /// the target's key, for keys EF's conventions wouldn't find (<c>Cust</c> for a customer).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="relation"/> isn't a relation.</exception>
    public static CodeProperty ForeignKey(this CodeProperty relation, string properties)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(properties);
        var attribute = (Find<DbHasOneAttribute>(relation) ?? Find<DbHasManyAttribute>(relation))
            ?? throw new ArgumentException($"{relation.Name} isn't a has-one or has-many relation.", nameof(relation));
        SetNamed(attribute, nameof(DbRelationAttribute.ForeignKey), properties);
        return relation;
    }

    /// <summary><c>[DbDefaultValue(value)]</c>: the database default (relational providers).</summary>
    public static CodeProperty DbDefault(this CodeProperty property, object? value)
    {
        Replace<DbDefaultValueAttribute>(property).HasPositionalArgument(value);
        return property;
    }

    /// <summary><c>[DbFormat(format)]</c>: how UIs and spreadsheets display the value.</summary>
    public static CodeProperty Format(this CodeProperty property, DataTypeFormat format)
    {
        Replace<DbFormatAttribute>(property).HasPositionalArgument(format);
        return property;
    }

    /// <summary><c>[Display(Name = name, Description = description)]</c>: the label UIs show.</summary>
    public static CodeProperty Display(this CodeProperty property, string name, string? description = null)
    {
        var display = Replace<DisplayAttribute>(property).HasNamedArgument(nameof(DisplayAttribute.Name), name);
        if (description is not null)
            display.HasNamedArgument(nameof(DisplayAttribute.Description), description);
        return property;
    }

    /// <summary><c>[Range(minimum, maximum)]</c> with whole-number bounds: validation only; no effect on the column.</summary>
    public static CodeProperty Range(this CodeProperty property, int minimum, int maximum)
    {
        Replace<RangeAttribute>(property).HasPositionalArgument(minimum).HasPositionalArgument(maximum);
        return property;
    }

    /// <summary><c>[Range(minimum, maximum)]</c>: validation only; no effect on the column.</summary>
    public static CodeProperty Range(this CodeProperty property, double minimum, double maximum)
    {
        Replace<RangeAttribute>(property).HasPositionalArgument(minimum).HasPositionalArgument(maximum);
        return property;
    }

    /// <summary><c>[RegularExpression(pattern)]</c>: validation only; no effect on the column.</summary>
    public static CodeProperty Matches(this CodeProperty property, string pattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        Replace<RegularExpressionAttribute>(property).HasPositionalArgument(pattern);
        return property;
    }

    /// <summary><c>[DbIndex]</c> on its own, optionally unique.</summary>
    public static CodeProperty Indexed(this CodeProperty property, bool unique = false)
    {
        var index = Replace<DbIndexAttribute>(property);
        if (unique)
            index.HasNamedArgument(nameof(DbIndexAttribute.Unique), true);
        return property;
    }

    /// <summary>
    /// A reference to one <paramref name="target"/> record (<c>[DbHasOne]</c>), nullable.
    /// <paramref name="inverseProperty"/> names the property on the target that points back.
    /// </summary>
    public static CodeProperty HasOne(this CodeClass record, string name, CodeClass target,
        DbRelationType inverse = DbRelationType.SingleSided, string? inverseProperty = null)
        => Relation<DbHasOneAttribute>(record, name, new CodeTypeRef(target.Name, target.Namespace) { Nullable = true }, inverse, inverseProperty);

    /// <summary>
    /// A list of <paramref name="target"/> records (<c>[DbHasMany]</c>), initialized empty.
    /// <paramref name="inverseProperty"/> names the property on the target that points back.
    /// </summary>
    public static CodeProperty HasMany(this CodeClass record, string name, CodeClass target,
        DbRelationType inverse = DbRelationType.ToOne, string? inverseProperty = null)
    {
        var property = Relation<DbHasManyAttribute>(record, name, CodeTypeRef.ListOf(new CodeTypeRef(target.Name, target.Namespace)), inverse, inverseProperty);
        property.DefaultValue = "[]";
        return property;
    }

    /// <summary>An owned value stored with the record (<c>[DbOwnsOne]</c>), nullable.</summary>
    public static CodeProperty OwnsOne(this CodeClass record, string name, CodeClass owned)
        => Relation<DbOwnsOneAttribute>(record, name, new CodeTypeRef(owned.Name, owned.Namespace) { Nullable = true }, DbRelationType.SingleSided, null);

    /// <summary>Owned values stored with the record (<c>[DbOwnsMany]</c>), initialized empty.</summary>
    public static CodeProperty OwnsMany(this CodeClass record, string name, CodeClass owned)
    {
        var property = Relation<DbOwnsManyAttribute>(record, name, CodeTypeRef.ListOf(new CodeTypeRef(owned.Name, owned.Namespace)), DbRelationType.SingleSided, null);
        property.DefaultValue = "[]";
        return property;
    }

    private static CodeProperty Relation<TAttribute>(CodeClass record, string name, CodeTypeRef type, DbRelationType inverse, string? inverseProperty)
        where TAttribute : DbRelationAttribute
    {
        var property = new CodeProperty { Name = name, Type = type };
        record.HasProperty(property);
        var attribute = property.HasAttribute<TAttribute>().HasNamedArgument(nameof(DbRelationAttribute.InverseRelation), inverse);
        if (inverseProperty is not null)
            attribute.HasNamedArgument(nameof(DbRelationAttribute.InverseProperty), inverseProperty);
        return property;
    }

    /// <summary>The property's attribute of type <typeparamref name="T"/>, added if missing.</summary>
    private static CodeAttribute Attribute<T>(CodeProperty property) where T : Attribute
        => Find<T>(property) ?? property.HasAttribute<T>();

    /// <summary>A fresh attribute of type <typeparamref name="T"/>, replacing any existing one.</summary>
    private static CodeAttribute Replace<T>(CodeProperty property) where T : Attribute
    {
        if (Find<T>(property) is { } existing)
            property.Attributes.Remove(existing);
        return property.HasAttribute<T>();
    }

    private static CodeAttribute? Find<T>(CodeProperty property) where T : Attribute
    {
        var type = CodeTypeRef.From<T>();
        return property.Attributes.FirstOrDefault(a => a.Type.Name == type.Name && (a.Type.Namespace is null || a.Type.Namespace == type.Namespace));
    }

    private static void SetNamed(CodeAttribute attribute, string name, object value)
    {
        attribute.Arguments.RemoveAll(a => a.ArgumentFormat == CodeArgumentFormat.NameEquals && a.Name == name);
        attribute.HasNamedArgument(name, value);
    }
}