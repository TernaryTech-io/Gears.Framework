using System.Linq.Expressions;
using System.Reflection;

namespace Gears.Data.Query;

/// <summary>
/// Applies a <see cref="QueryModel"/> to an <see cref="IQueryable{T}"/>, for data sources that query
/// through a LINQ provider (Entity Framework Core, MongoDB's and LiteDB's LINQ). Each field's
/// <see cref="QueryField.StoredName"/> is the name of a property of <c>T</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Text matching ignores case (<c>ToLower()</c> on both sides).</item>
/// <item><see cref="FilterOperator.NotEquals"/>, <see cref="FilterOperator.NotContains"/> and
/// <see cref="FilterOperator.NotIn"/> don't match rows without a value, as in SQL.</item>
/// <item>Key values (<see cref="QueryKey"/>) become the property's type through its conversion from
/// <c>byte[]</c> (an implicit or explicit operator, or a constructor).</item>
/// <item><see cref="QueryModel.Columns"/> is ignored: whole records are returned. Summarizing queries are refused.</item>
/// </list>
/// </remarks>
public static class LinqTranslator
{
    private static readonly MethodInfo ToLower = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;
    private static readonly MethodInfo StringContains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
    private static readonly MethodInfo StringStartsWith = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
    private static readonly MethodInfo StringEndsWith = typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!;

    /// <summary>Filters, sorts and pages <paramref name="records"/>.</summary>
    /// <exception cref="QueryException">The query doesn't fit <paramref name="source"/>.</exception>
    public static IQueryable<T> Apply<T>(IQueryable<T> records, QueryModel query, QuerySource source)
    {
        var resolved = ResolvedQuery.Resolve(query, source).WithoutJoins();
        if (resolved.Summarizes)
            throw new QueryException("Grouped queries return totals, not records; translate them with QueryTranslator.");
        var result = Filter(records, resolved);
        result = Sort(result, resolved);
        if (resolved.Skip > 0)
            result = result.Skip(resolved.Skip);
        if (resolved.Take is { } take)
            result = result.Take(take);
        return result;
    }

    /// <summary>Only filters <paramref name="records"/>, for counting the rows a query matches.</summary>
    /// <exception cref="QueryException">The query doesn't fit <paramref name="source"/>.</exception>
    public static IQueryable<T> Where<T>(IQueryable<T> records, QueryModel query, QuerySource source)
        => Filter(records, ResolvedQuery.Resolve(query, source).WithoutJoins());

    private static IQueryable<T> Filter<T>(IQueryable<T> records, ResolvedQuery query)
    {
        if (query.Filter is null)
            return records;
        var parameter = Expression.Parameter(typeof(T), "r");
        var body = Group(parameter, query.Filter);
        return records.Where(Expression.Lambda<Func<T, bool>>(body, parameter));
    }

    private static IQueryable<T> Sort<T>(IQueryable<T> records, ResolvedQuery query)
    {
        var first = true;
        foreach (var (field, descending) in query.Sort)
        {
            var parameter = Expression.Parameter(typeof(T), "r");
            var member = Property(parameter, field);
            var key = Expression.Lambda(member, parameter);
            var method = first
                ? descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy)
                : descending ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy);
            records = (IQueryable<T>)records.Provider.CreateQuery(Expression.Call(typeof(Queryable), method,
                [typeof(T), member.Type], records.Expression, Expression.Quote(key)));
            first = false;
        }
        return records;
    }

    private static Expression Group(ParameterExpression record, ResolvedGroup group)
    {
        Expression? body = null;
        foreach (var child in group.Children)
        {
            var part = child switch
            {
                ResolvedGroup nested => Group(record, nested),
                ResolvedCondition condition => Condition(record, condition),
                _ => throw new QueryException("Unknown filter.")
            };
            body = body is null ? part : group.Logic == FilterLogic.And ? Expression.AndAlso(body, part) : Expression.OrElse(body, part);
        }
        return body ?? Expression.Constant(true);
    }

    private static Expression Condition(ParameterExpression record, ResolvedCondition condition)
    {
        var member = Property(record, condition.Field);
        var type = member.Type;
        var nullable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        Expression HasValue() => nullable ? Expression.NotEqual(member, Expression.Constant(null, type)) : Expression.Constant(true);
        Expression Value(int index) => Expression.Constant(Convert(condition.Values[index], type, condition.Field), type);

        if (type == typeof(string))
        {
            Expression Lower(Expression e) => Expression.Call(e, ToLower);
            Expression Text(int index) => Expression.Constant(((string)condition.Values[index]).ToLowerInvariant());
            Expression Match(MethodInfo method) => Expression.AndAlso(HasValue(), Expression.Call(Lower(member), method, Text(0)));
            var empty = Expression.OrElse(Expression.Equal(member, Expression.Constant(null, type)), Expression.Equal(member, Expression.Constant("")));
            switch (condition.Operator)
            {
                case FilterOperator.Equals: return Expression.AndAlso(HasValue(), Expression.Equal(Lower(member), Text(0)));
                case FilterOperator.NotEquals: return Expression.AndAlso(HasValue(), Expression.NotEqual(Lower(member), Text(0)));
                case FilterOperator.Contains: return Match(StringContains);
                case FilterOperator.NotContains: return Expression.AndAlso(HasValue(), Expression.Not(Expression.Call(Lower(member), StringContains, Text(0))));
                case FilterOperator.StartsWith: return Match(StringStartsWith);
                case FilterOperator.EndsWith: return Match(StringEndsWith);
                case FilterOperator.IsEmpty: return empty;
                case FilterOperator.IsNotEmpty: return Expression.Not(empty);
                case FilterOperator.In or FilterOperator.NotIn:
                    var any = condition.Values.Select((_, i) => (Expression)Expression.Equal(Lower(member), Text(i))).Aggregate(Expression.OrElse);
                    return Expression.AndAlso(HasValue(), condition.Operator == FilterOperator.In ? any : Expression.Not(any));
            }
        }

        switch (condition.Operator)
        {
            case FilterOperator.Equals: return Expression.Equal(member, Value(0));
            case FilterOperator.NotEquals: return Expression.AndAlso(HasValue(), Expression.NotEqual(member, Value(0)));
            case FilterOperator.GreaterThan: return Expression.GreaterThan(member, Value(0));
            case FilterOperator.GreaterThanOrEqual: return Expression.GreaterThanOrEqual(member, Value(0));
            case FilterOperator.LessThan: return Expression.LessThan(member, Value(0));
            case FilterOperator.LessThanOrEqual: return Expression.LessThanOrEqual(member, Value(0));
            case FilterOperator.Between: return Expression.AndAlso(Expression.GreaterThanOrEqual(member, Value(0)), Expression.LessThanOrEqual(member, Value(1)));
            case FilterOperator.IsEmpty: return nullable ? Expression.Equal(member, Expression.Constant(null, type)) : Expression.Constant(false);
            case FilterOperator.IsNotEmpty: return HasValue();
            case FilterOperator.In or FilterOperator.NotIn:
                var any = condition.Values.Select((_, i) => (Expression)Expression.Equal(member, Value(i))).Aggregate(Expression.OrElse);
                return condition.Operator == FilterOperator.In ? any : Expression.AndAlso(HasValue(), Expression.Not(any));
        }
        throw new QueryException($"{condition.Field.Name} can't use {condition.Operator}.");
    }

    private static MemberExpression Property(ParameterExpression record, QueryField field)
    {
        var property = record.Type.GetProperty(field.StoredName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
            ?? throw new QueryException($"{record.Type.Name} has no property {field.StoredName}.");
        return Expression.Property(record, property);
    }

    /// <summary>A parsed value (see <see cref="QueryValues.Parse"/>) as the property's type.</summary>
    private static object? Convert(object value, Type type, QueryField field)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (target.IsInstanceOfType(value))
            return value;
        try
        {
            if (value is QueryKey key)
                return FromBytes(key.Bytes, target)
                    ?? throw new QueryException($"{field.Name} ({target.Name}) can't be compared with a key.");
            if (target == typeof(DateTimeOffset) && value is DateTime dateTime)
                return new DateTimeOffset(dateTime.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dateTime, DateTimeKind.Utc) : dateTime);
            if (target.IsEnum)
                return Enum.ToObject(target, value);
            return System.Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is InvalidCastException or OverflowException or FormatException)
        {
            throw new QueryException($"'{value}' doesn't fit {field.Name} ({target.Name}).");
        }
    }

    private static object? FromBytes(byte[] bytes, Type target)
    {
        if (target == typeof(byte[]))
            return bytes;
        var operators = target.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name is "op_Implicit" or "op_Explicit" && m.ReturnType == target
                && m.GetParameters() is [{ ParameterType: var p }] && p == typeof(byte[]));
        if (operators is not null)
            return operators.Invoke(null, [bytes]);
        return target.GetConstructor([typeof(byte[])])?.Invoke([bytes]);
    }
}
