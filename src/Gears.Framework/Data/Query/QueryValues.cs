using System.Globalization;

namespace Gears.Data.Query;

/// <summary>A Gears.Data <c>Key</c> value: 12 bytes. Each dialect writes it as the provider stores keys.</summary>
/// <param name="Bytes">The key's bytes.</param>
public sealed record QueryKey(byte[] Bytes)
{
    /// <summary>The bytes as lower-case hex, as <c>Key.ToHexString()</c> writes them.</summary>
    public string Hex => Convert.ToHexString(Bytes).ToLowerInvariant();

    /// <inheritdoc/>
    public override string ToString() => Hex;
}

/// <summary>A query that can't be translated: an unknown field, an operator the type doesn't support, a bad value.</summary>
public sealed class QueryException(string message) : Exception(message);

/// <summary>Field types' operators and values.</summary>
public static class QueryValues
{
    private static readonly FilterOperator[] Presence = [FilterOperator.IsEmpty, FilterOperator.IsNotEmpty];
    private static readonly FilterOperator[] Identity = [FilterOperator.Equals, FilterOperator.NotEquals, FilterOperator.In, FilterOperator.NotIn, .. Presence];
    private static readonly FilterOperator[] Ordered =
    [
        FilterOperator.Equals, FilterOperator.NotEquals, FilterOperator.GreaterThan, FilterOperator.GreaterThanOrEqual,
        FilterOperator.LessThan, FilterOperator.LessThanOrEqual, FilterOperator.Between, FilterOperator.In, FilterOperator.NotIn, .. Presence
    ];
    private static readonly FilterOperator[] Textual =
    [
        FilterOperator.Equals, FilterOperator.NotEquals, FilterOperator.Contains, FilterOperator.NotContains,
        FilterOperator.StartsWith, FilterOperator.EndsWith, FilterOperator.In, FilterOperator.NotIn, .. Presence
    ];

    /// <summary>The operators a field type supports.</summary>
    public static IReadOnlyList<FilterOperator> OperatorsFor(QueryFieldType type) => type switch
    {
        QueryFieldType.Text => Textual,
        QueryFieldType.Boolean => [FilterOperator.Equals, FilterOperator.NotEquals, .. Presence],
        QueryFieldType.Key or QueryFieldType.Guid => Identity,
        _ => Ordered
    };

    /// <summary>
    /// Parses a value written in invariant form: numbers with a point, <c>true</c>/<c>false</c>,
    /// ISO 8601 dates and times (<c>2026-10-28T14:30</c>, <c>2026-10-28</c>, <c>14:30</c>), GUIDs,
    /// and keys as 24 hex digits.
    /// </summary>
    /// <returns>A <see cref="string"/>, <see cref="long"/>, <see cref="decimal"/>, <see cref="double"/>, <see cref="bool"/>,
    /// <see cref="System.DateTime"/>, <see cref="DateOnly"/>, <see cref="TimeOnly"/>, <see cref="System.Guid"/> or <see cref="QueryKey"/>.</returns>
    /// <exception cref="QueryException">The value isn't valid for the field.</exception>
    public static object Parse(QueryField field, string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (field.Type == QueryFieldType.Text)
            return value ?? string.Empty;
        if (text.Length == 0)
            throw new QueryException($"{field.Name} needs a value.");

        var invariant = CultureInfo.InvariantCulture;
        object? parsed = field.Type switch
        {
            QueryFieldType.Integer => long.TryParse(text, NumberStyles.Integer, invariant, out var l) ? l : null,
            QueryFieldType.Decimal => decimal.TryParse(text, NumberStyles.Number, invariant, out var m) ? m : null,
            QueryFieldType.Double => double.TryParse(text, NumberStyles.Float, invariant, out var d) ? d : null,
            QueryFieldType.Boolean => bool.TryParse(text, out var b) ? b : null,
            QueryFieldType.DateTime => System.DateTime.TryParse(text, invariant, DateTimeStyles.RoundtripKind, out var dt) ? dt : null,
            QueryFieldType.Date => DateOnly.TryParse(text, invariant, out var date) ? date : null,
            QueryFieldType.Time => TimeOnly.TryParse(text, invariant, out var time) ? time : null,
            QueryFieldType.Guid => System.Guid.TryParse(text, out var g) ? g : null,
            QueryFieldType.Key => text.Length == 24 && TryHex(text, out var bytes) ? new QueryKey(bytes) : null,
            _ => null
        };
        return parsed ?? throw new QueryException($"'{value}' isn't a valid {Describe(field.Type)} for {field.Name}.");
    }

    /// <summary>
    /// Whether a join can match fields of these types: the same type, or two numbers (whole,
    /// decimal or floating-point).
    /// </summary>
    public static bool CanMatch(QueryFieldType a, QueryFieldType b)
        => a == b || (IsNumber(a) && IsNumber(b));

    private static bool IsNumber(QueryFieldType type) => type is QueryFieldType.Integer or QueryFieldType.Decimal or QueryFieldType.Double;

    /// <summary>How a type's values are described in messages.</summary>
    public static string Describe(QueryFieldType type) => type switch
    {
        QueryFieldType.Key => "key (24 hex digits)",
        QueryFieldType.Integer => "whole number",
        QueryFieldType.Decimal or QueryFieldType.Double => "number",
        QueryFieldType.Boolean => "true or false",
        QueryFieldType.DateTime => "date and time",
        QueryFieldType.Date => "date",
        QueryFieldType.Time => "time",
        QueryFieldType.Guid => "GUID",
        _ => "text"
    };

    private static bool TryHex(string text, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromHexString(text);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}

/// <summary>A query checked against its sources: fields resolved and values parsed, ready for a translator.</summary>
/// <remarks>
/// A joined field is a copy of its source's field named <c>{Join}.{Field}</c>, so every field of a
/// query has its own name; <see cref="TableOf"/> gives the table (the join's name, or the main
/// source's) it's read from.
/// </remarks>
internal sealed class ResolvedQuery
{
    public required QuerySource Source { get; init; }
    public required IReadOnlyList<QueryField> Columns { get; init; }
    public ResolvedGroup? Filter { get; init; }
    public required IReadOnlyList<(QueryField Field, bool Descending)> Sort { get; init; }
    public int Skip { get; init; }
    public int? Take { get; init; }
    public IReadOnlyList<ResolvedGroupBy> Groups { get; init; } = [];
    public IReadOnlyList<ResolvedAggregate> Aggregates { get; init; } = [];
    public IReadOnlyList<ResolvedJoin> Joins { get; init; } = [];
    private IReadOnlyDictionary<QueryField, string> Tables { get; init; } = new Dictionary<QueryField, string>();

    /// <summary>Whether the query returns groups and totals rather than rows; <see cref="Columns"/> are then its outputs.</summary>
    public bool Summarizes => Groups.Count > 0 || Aggregates.Count > 0;

    /// <summary>The table alias a field is read from: its join's name, or the main source's.</summary>
    public string TableOf(QueryField field) => Tables.TryGetValue(field, out var table) ? table : Source.Name;

    /// <summary>Checks <paramref name="query"/> against <paramref name="source"/>.</summary>
    /// <exception cref="QueryException">The query doesn't fit the source.</exception>
    public static ResolvedQuery Resolve(QueryModel query, QuerySource source) => Resolve(query, [source]);

    /// <summary>Checks <paramref name="query"/> against <paramref name="sources"/>: its main source and the ones it joins.</summary>
    /// <exception cref="QueryException">The query doesn't fit the sources.</exception>
    public static ResolvedQuery Resolve(QueryModel query, IReadOnlyCollection<QuerySource> sources)
    {
        var source = SourceNamed(sources, query.Source)
            ?? throw new QueryException(sources.Count == 1
                ? $"The query is for {query.Source}, not {sources.First().Name}."
                : $"There's no source {query.Source}.");
        if (query.Skip < 0)
            throw new QueryException("Skip can't be negative.");
        if (query.Take is < 0)
            throw new QueryException("Take can't be negative.");

        var scope = new Scope(source);
        var joins = query.Joins.Select(j => scope.Join(j, sources)).ToList();

        var filter = query.Filter is null ? null : ResolveGroup(query.Filter, scope.FieldOf);
        var groups = query.GroupBy.Select(g => ResolveGroupBy(g, scope)).ToList();
        var aggregates = query.Aggregates.Select(a => ResolveAggregate(a, scope)).ToList();
        IReadOnlyList<QueryField> columns;
        List<(QueryField, bool)> sort;
        if (groups.Count > 0 || aggregates.Count > 0)
        {
            columns = [.. groups.Select(g => g.Output), .. aggregates.Select(a => a.Output)];
            var duplicate = columns.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (duplicate is not null)
                throw new QueryException($"Two columns are named {duplicate.Key}. Name the totals apart.");
            sort = query.Sort.Select(s => (columns.FirstOrDefault(c => string.Equals(c.Name, s.Field, StringComparison.OrdinalIgnoreCase))
                ?? throw new QueryException($"Sort by a group or a total; {s.Field} is neither."), s.Descending)).ToList();
        }
        else
        {
            columns = query.Columns.Count == 0
                ? [.. source.Fields, .. joins.SelectMany(j => j.Fields)]
                : query.Columns.Select(scope.FieldOf).Distinct().ToList();
            sort = query.Sort.Select(s => (scope.FieldOf(s.Field), s.Descending)).ToList();
        }
        return new ResolvedQuery
        {
            Source = source,
            Columns = columns,
            Filter = filter is { Children.Count: > 0 } ? filter : null,
            Sort = sort,
            Skip = query.Skip,
            Take = query.Take,
            Groups = groups,
            Aggregates = aggregates,
            Joins = joins,
            Tables = scope.Tables
        };
    }

    /// <summary>This query, for callers that read one source's records (LINQ, records in memory).</summary>
    /// <exception cref="QueryException">It joins.</exception>
    public ResolvedQuery WithoutJoins()
        => Joins.Count == 0 ? this : throw new QueryException("This query can't join other sources.");

    private static QuerySource? SourceNamed(IEnumerable<QuerySource> sources, string? name)
        => sources.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    private static ResolvedGroupBy ResolveGroupBy(QueryGroup group, Scope scope)
    {
        var field = scope.FieldOf(group.Field);
        if (group.Bucket is not null && field.Type is not (QueryFieldType.DateTime or QueryFieldType.Date))
            throw new QueryException($"{field.Name} isn't a date, so it can't be grouped by {group.Bucket.Value.ToString().ToLowerInvariant()}.");
        var output = group.Bucket is null ? field.Type : QueryFieldType.Text;
        // A joined field's column keeps its join's dot (Customer.Region).
        var name = scope.IsJoined(field) ? field.Name : Checked(field.Name);
        return new ResolvedGroupBy(field, group.Bucket, new QueryField(name, name, output));
    }

    private static ResolvedAggregate ResolveAggregate(QueryAggregate aggregate, Scope scope)
    {
        var field = aggregate.Field is null ? null : scope.FieldOf(aggregate.Field);
        var numeric = field?.Type is QueryFieldType.Integer or QueryFieldType.Decimal or QueryFieldType.Double;
        var ordered = numeric || field?.Type is QueryFieldType.DateTime or QueryFieldType.Date or QueryFieldType.Time or QueryFieldType.Text;
        var type = aggregate.Function switch
        {
            AggregateFunction.Count => QueryFieldType.Integer,
            _ when field is null => throw new QueryException($"{aggregate.Function} needs a field."),
            AggregateFunction.Sum when numeric => field.Type,
            AggregateFunction.Average when numeric => field.Type == QueryFieldType.Decimal ? QueryFieldType.Decimal : QueryFieldType.Double,
            AggregateFunction.Minimum or AggregateFunction.Maximum when ordered => field.Type,
            _ => throw new QueryException($"{field.Name} ({QueryValues.Describe(field.Type)}) can't have a {aggregate.Function.ToString().ToLowerInvariant()}.")
        };
        // A joined field's default name keeps its join's dot (Sum of Lines.Quantity); a name given is checked.
        var name = string.IsNullOrWhiteSpace(aggregate.Name)
            ? field is null ? "Count" : $"{aggregate.Function} of {field.Name}"
            : Checked(aggregate.Name.Trim());
        if (field is null || !scope.IsJoined(field))
            name = Checked(name);
        return new ResolvedAggregate(aggregate.Function, field, new QueryField(name, name, type));
    }

    // Column and join names become SQL aliases and MongoDB field names.
    private static string Checked(string name, string what = "A column")
        => name.Contains('.') || name.StartsWith('$') || name.Length > 60
            ? throw new QueryException($"{what} can't be named {name}: no dots, no leading $, at most 60 characters.")
            : name;

    private static ResolvedGroup ResolveGroup(FilterGroup group, Func<string, QueryField> fieldOf)
    {
        var children = new List<object>();
        foreach (var child in group.Children)
        {
            switch (child)
            {
                case FilterGroup nested:
                    var resolved = ResolveGroup(nested, fieldOf);
                    // Empty groups match everything, so they add nothing.
                    if (resolved.Children.Count > 0)
                        children.Add(resolved);
                    break;
                case FilterCondition condition:
                    children.Add(ResolveCondition(condition, fieldOf));
                    break;
            }
        }
        return new ResolvedGroup(group.Logic, children);
    }

    private static ResolvedCondition ResolveCondition(FilterCondition condition, Func<string, QueryField> fieldOf)
    {
        var field = fieldOf(condition.Field);
        if (!QueryValues.OperatorsFor(field.Type).Contains(condition.Operator))
            throw new QueryException($"{field.Name} ({QueryValues.Describe(field.Type)}) can't use {condition.Operator}.");

        IReadOnlyList<object> values = condition.Operator switch
        {
            FilterOperator.IsEmpty or FilterOperator.IsNotEmpty => [],
            FilterOperator.Between => condition.Values is { Count: 2 } pair
                ? pair.Select(v => QueryValues.Parse(field, v)).ToList()
                : throw new QueryException($"Between on {field.Name} needs two values."),
            FilterOperator.In or FilterOperator.NotIn => condition.Values is { Count: > 0 } list
                ? list.Select(v => QueryValues.Parse(field, v)).ToList()
                : throw new QueryException($"{condition.Operator} on {field.Name} needs at least one value."),
            _ => [QueryValues.Parse(field, condition.Value)]
        };
        if (condition.Operator is FilterOperator.Contains or FilterOperator.NotContains or FilterOperator.StartsWith or FilterOperator.EndsWith
            && values[0] is string { Length: 0 })
            throw new QueryException($"{condition.Operator} on {field.Name} needs a value.");
        return new ResolvedCondition(field, condition.Operator, values);
    }

    /// <summary>The main source and the joins resolved so far: what a field name can name.</summary>
    private sealed class Scope(QuerySource main)
    {
        // By join name: its source, its fields (copies named {Join}.{Field}) by the source's field
        // name, and whether its rows can be missing (a left join, or joined to one).
        private readonly Dictionary<string, (QuerySource Source, Dictionary<string, QueryField> Fields, bool Optional)> _joins
            = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The joined fields' tables (join names); the main source's fields aren't in it.</summary>
        public Dictionary<QueryField, string> Tables { get; } = [];

        public bool IsJoined(QueryField field) => Tables.ContainsKey(field);

        public ResolvedJoin Join(QueryJoin join, IReadOnlyCollection<QuerySource> sources)
        {
            var given = join.Name?.Trim();
            var name = string.IsNullOrEmpty(given) ? throw new QueryException("Every join needs a name.") : Checked(given, "A join");
            if (string.Equals(name, main.Name, StringComparison.OrdinalIgnoreCase) || _joins.ContainsKey(name))
                throw new QueryException($"Two parts of the query are named {name}. Name the joins apart.");
            var source = SourceNamed(sources, join.Source)
                ?? throw new QueryException(string.IsNullOrWhiteSpace(join.Source) ? $"Choose what {name} joins." : $"There's no source {join.Source} for {name} to join.");

            // What it's joined to: the main source, or an earlier join.
            var fromName = join.From?.Trim();
            var fromMain = string.IsNullOrEmpty(fromName) || string.Equals(fromName, main.Name, StringComparison.OrdinalIgnoreCase);
            if (!fromMain && !_joins.ContainsKey(fromName!))
                throw new QueryException($"{name} is joined to {fromName}, which isn't an earlier join.");
            var from = fromMain ? default : _joins[fromName!];

            if (join.On.Count == 0)
                throw new QueryException(join.Relation is { Length: > 0 } relation
                    ? $"{name} follows {relation}, but its fields weren't matched."
                    : $"Choose the fields {name} matches on.");

            var optional = join.Kind == JoinKind.Left || (!fromMain && from.Optional);
            var fields = source.Fields.ToDictionary(f => f.Name,
                f => new QueryField($"{name}.{f.Name}", f.StoredName, f.Type, f.Nullable || optional), StringComparer.OrdinalIgnoreCase);
            var on = new List<(QueryField From, QueryField To)>();
            foreach (var pair in join.On)
            {
                var left = fromMain
                    ? main.Field(pair.From) ?? throw new QueryException($"{main.Name} has no field {pair.From} for {name} to match.")
                    : from.Fields.GetValueOrDefault(pair.From) ?? throw new QueryException($"{fromName} has no field {pair.From} for {name} to match.");
                var right = fields.GetValueOrDefault(pair.To) ?? throw new QueryException($"{source.Name} has no field {pair.To} for {name} to match.");
                if (!QueryValues.CanMatch(left.Type, right.Type))
                    throw new QueryException($"{name} can't match {left.Name} ({QueryValues.Describe(left.Type)}) with {right.Name} ({QueryValues.Describe(right.Type)}).");
                on.Add((left, right));
            }

            _joins[name] = (source, fields, optional);
            foreach (var field in fields.Values)
                Tables[field] = name;
            // Its own condition names only its own fields: Kind, or Files.Kind.
            QueryField Own(string field)
            {
                var dot = field.IndexOf('.');
                var bare = dot >= 0 && string.Equals(field[..dot], name, StringComparison.OrdinalIgnoreCase) ? field[(dot + 1)..] : field;
                return fields.GetValueOrDefault(bare)
                    ?? throw new QueryException($"{name}'s condition names {field}: it can name only {name}'s own fields ({source.Name}).");
            }
            var where = join.Where is null ? null : ResolveGroup(join.Where, Own);
            return new ResolvedJoin(name, source, fromMain ? main.Name : fromName!, join.Kind, on, [.. source.Fields.Select(f => fields[f.Name])],
                where is { Children.Count: > 0 } ? where : null);
        }

        /// <summary>A field as the query names it: <c>Total</c> (or <c>Order.Total</c>) for the main source's, <c>Customer.Name</c> for a join's.</summary>
        public QueryField FieldOf(string name)
        {
            var dot = name.IndexOf('.');
            if (dot < 0)
                return main.Field(name) ?? throw new QueryException($"{main.Name} has no field {name}.");
            var table = name[..dot];
            var field = name[(dot + 1)..];
            if (string.Equals(table, main.Name, StringComparison.OrdinalIgnoreCase))
                return main.Field(field) ?? throw new QueryException($"{main.Name} has no field {field}.");
            if (!_joins.TryGetValue(table, out var join))
                throw new QueryException($"There's no join {table} for {name}.");
            return join.Fields.GetValueOrDefault(field) ?? throw new QueryException($"{table} ({join.Source.Name}) has no field {field}.");
        }
    }
}

/// <summary>A join checked against its sources.</summary>
/// <param name="Name">Its name: its table's alias, and its fields' prefix.</param>
/// <param name="Source">The joined source.</param>
/// <param name="From">The alias of what it's joined to: the main source's name or an earlier join's.</param>
/// <param name="Kind">Which rows it keeps.</param>
/// <param name="On">The pairs of fields that must be equal: what it's joined to's, then its own.</param>
/// <param name="Fields">Its fields, named <c>{Name}.{Field}</c>, in the source's order.</param>
/// <param name="Where">Its own condition on the joined rows (its fields), or null for none.</param>
internal sealed record ResolvedJoin(string Name, QuerySource Source, string From, JoinKind Kind,
    IReadOnlyList<(QueryField From, QueryField To)> On, IReadOnlyList<QueryField> Fields, ResolvedGroup? Where = null);

/// <summary>A field a summarizing query groups by, and its result column.</summary>
internal sealed record ResolvedGroupBy(QueryField Field, DateBucket? Bucket, QueryField Output);

/// <summary>A total of a summarizing query, and its result column.</summary>
internal sealed record ResolvedAggregate(AggregateFunction Function, QueryField? Field, QueryField Output);

/// <summary>A group whose children are <see cref="ResolvedGroup"/>s and <see cref="ResolvedCondition"/>s.</summary>
internal sealed record ResolvedGroup(FilterLogic Logic, IReadOnlyList<object> Children);

/// <summary>A condition with its field and parsed values.</summary>
internal sealed record ResolvedCondition(QueryField Field, FilterOperator Operator, IReadOnlyList<object> Values);
