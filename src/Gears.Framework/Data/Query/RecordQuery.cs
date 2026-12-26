using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using Gears.Data.Query;

namespace Gears.Data.Api.Query;

/// <summary>
/// The body of <c>POST api/{interface}/{record}/query</c>: which records, in what order, which
/// page. Field names are the record type's property names (any case).
/// </summary>
public sealed class RecordQuery
{
    /// <summary>Which records; <see langword="null"/> or an empty group returns all.</summary>
    public FilterGroup? Filter { get; set; }

    /// <summary>The order, most significant first. Without one, the data source's natural order.</summary>
    public List<QuerySort> Sort { get; set; } = [];

    /// <summary>Records to skip.</summary>
    public int Skip { get; set; }

    /// <summary>The page size.</summary>
    public int Take { get; set; } = 100;
}

/// <summary>A page of records and how many match in all.</summary>
/// <param name="Items">The records.</param>
/// <param name="Total">The records matching the filter, ignoring paging.</param>
public sealed record RecordPage(object[] Items, long Total);

/// <summary>A record type's properties as query fields.</summary>
public static class RecordQuerySchema
{
    /// <summary>
    /// The queryable properties of <paramref name="recordType"/>: <c>Id</c>, other keys (such as a
    /// relation's foreign key) and simple values. Navigations, collections and
    /// <see cref="NotMappedAttribute"/> properties are left out.
    /// </summary>
    public static QuerySource For(Type recordType)
        => new(recordType.Name, recordType.Name,
            [.. recordType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && !p.IsDefined(typeof(NotMappedAttribute)))
                .Select(p => (Property: p, Type: FieldType(p.PropertyType)))
                .Where(p => p.Type is not null)
                .Select(p => new QueryField(p.Property.Name, p.Property.Name, p.Type!.Value,
                    !p.Property.PropertyType.IsValueType || Nullable.GetUnderlyingType(p.Property.PropertyType) is not null))]);

    private static QueryFieldType? FieldType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(Key))
            return QueryFieldType.Key;
        if (type == typeof(string))
            return QueryFieldType.Text;
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
            return QueryFieldType.Integer;
        if (type == typeof(decimal))
            return QueryFieldType.Decimal;
        if (type == typeof(double) || type == typeof(float))
            return QueryFieldType.Double;
        if (type == typeof(bool))
            return QueryFieldType.Boolean;
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset))
            return QueryFieldType.DateTime;
        if (type == typeof(DateOnly))
            return QueryFieldType.Date;
        if (type == typeof(TimeOnly))
            return QueryFieldType.Time;
        if (type == typeof(Guid))
            return QueryFieldType.Guid;
        return null;
    }
}
