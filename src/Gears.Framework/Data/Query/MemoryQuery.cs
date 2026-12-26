namespace Gears.Data.Query;

/// <summary>A query's result in memory: its columns, the page of rows, and how many rows (or groups) matched.</summary>
/// <param name="Columns">The columns, in order: the fields asked for (all of them when none were), or a summary's groups then totals.</param>
/// <param name="Rows">The page's values, in <paramref name="Columns"/>' order.</param>
/// <param name="Total">How many rows matched, or how many groups a summary has, before paging.</param>
public sealed record MemoryQueryResult(IReadOnlyList<QueryField> Columns, IReadOnlyList<object?[]> Rows, long Total);

/// <summary>
/// Runs a <see cref="QueryModel"/> over records already in memory, without a LINQ provider or a
/// typed class: each record is a lookup of a stored name's value, as for <see cref="QuerySummarizer"/>.
/// For data read into memory at run time, such as a file loaded by its model.
/// </summary>
/// <remarks>
/// The same rules as <see cref="LinqTranslator"/>:
/// <list type="bullet">
/// <item>Text matching ignores case.</item>
/// <item><see cref="FilterOperator.NotEquals"/>, <see cref="FilterOperator.NotContains"/> and
/// <see cref="FilterOperator.NotIn"/> don't match rows without a value, as in SQL; nor does any comparison.</item>
/// </list>
/// Sorting puts rows without a value first (last when descending). Summaries are grouped and
/// totalled by <see cref="QuerySummarizer"/>.
/// </remarks>
public static class MemoryQuery
{
    /// <summary>Filters, sorts and pages <paramref name="records"/>, or groups and totals them.</summary>
    /// <param name="query">The query.</param>
    /// <param name="source">What the records are: their fields, by stored name.</param>
    /// <param name="records">The records: each a lookup of a stored name's value (.NET values: text, numbers, dates…).</param>
    /// <exception cref="QueryException">The query doesn't fit <paramref name="source"/>, or it joins.</exception>
    public static MemoryQueryResult Run(QueryModel query, QuerySource source, IEnumerable<Func<string, object?>> records)
        => Run(ResolvedQuery.Resolve(query, source).WithoutJoins(), records, field => field.StoredName);

    /// <summary>
    /// Runs <paramref name="query"/>, joins included, over records in memory: for databases that
    /// can't join (LiteDB). Each join matches its pairs' values as the SQL dialects do: equal
    /// values (whole and decimal numbers alike), never an empty one; a join keeping rows without a
    /// match gives them empty fields.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="sources">Its main source and every source it joins, by <see cref="QuerySource.Name"/>.</param>
    /// <param name="records">A source's records, by its name: each a lookup of a stored name's value. Each source is read once.</param>
    /// <exception cref="QueryException">The query doesn't fit the sources.</exception>
    public static MemoryQueryResult Run(QueryModel query, IReadOnlyCollection<QuerySource> sources, Func<string, IEnumerable<Func<string, object?>>> records)
    {
        var resolved = ResolvedQuery.Resolve(query, sources);
        if (resolved.Joins.Count == 0)
            return Run(resolved, records(resolved.Source.Name), field => field.StoredName);

        // A row is a record per table: the main source's, then each join's (none where a join kept a row without a match).
        List<Dictionary<string, Func<string, object?>?>> rows = [.. records(resolved.Source.Name)
            .Select(r => new Dictionary<string, Func<string, object?>?>(StringComparer.OrdinalIgnoreCase) { [resolved.Source.Name] = r })];
        foreach (var join in resolved.Joins)
        {
            var index = new Dictionary<string, List<Func<string, object?>>>(StringComparer.Ordinal);
            // Its own condition (QueryJoin.Where): only records that match it are joined.
            var own = join.Where is { } where ? Group(where, field => field.StoredName) : null;
            foreach (var record in records(join.Source.Name).Where(r => own is null || own(r)))
                if (MatchKey(join.On.Select(p => record(p.To.StoredName))) is { } key)
                {
                    if (!index.TryGetValue(key, out var list))
                        index[key] = list = [];
                    list.Add(record);
                }
            var joined = new List<Dictionary<string, Func<string, object?>?>>();
            foreach (var row in rows)
            {
                var from = row.GetValueOrDefault(join.From);
                var matches = from is not null && MatchKey(join.On.Select(p => from(p.From.StoredName))) is { } key && index.TryGetValue(key, out var found)
                    ? found : [];
                if (matches.Count == 0 && join.Kind == JoinKind.Left)
                    joined.Add(With(row, join.Name, null));
                foreach (var match in matches)
                    joined.Add(With(row, join.Name, match));
            }
            rows = joined;
        }

        // Every field by its name in the query (Number, Customer.Name), read from its table's record.
        var fields = new Dictionary<string, QueryField>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in resolved.Source.Fields.Concat(resolved.Joins.SelectMany(j => j.Fields)))
            fields[field.Name] = field;
        var lookups = rows.Select(row => (Func<string, object?>)(name =>
            fields.TryGetValue(name, out var field) && row.GetValueOrDefault(resolved.TableOf(field)) is { } record ? record(field.StoredName) : null));
        return Run(resolved, lookups, field => field.Name);
    }

    private static Dictionary<string, Func<string, object?>?> With(Dictionary<string, Func<string, object?>?> row, string table, Func<string, object?>? record)
        => new(row, StringComparer.OrdinalIgnoreCase) { [table] = record };

    /// <summary>
    /// The values a join matches, as one key: numbers by value (2 and 2.0 alike), keys and text as
    /// text; <see langword="null"/> when one is empty, which matches nothing.
    /// </summary>
    private static string? MatchKey(IEnumerable<object?> values)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var parts = new List<string>();
        foreach (var value in values)
        {
            switch (value)
            {
                case null:
                    return null;
                case byte or sbyte or short or ushort or int or uint or long or ulong or decimal:
                    parts.Add("n:" + Normal(Convert.ToDecimal(value, invariant)));
                    break;
                case double or float:
                    var d = Convert.ToDouble(value, invariant);
                    parts.Add("n:" + (Math.Abs(d) < 7.9e28 ? Normal((decimal)d) : d.ToString("R", invariant)));
                    break;
                case byte[] bytes:
                    parts.Add("s:" + Convert.ToHexString(bytes).ToLowerInvariant());
                    break;
                case DateTime dt:
                    parts.Add("t:" + dt.ToUniversalTime().Ticks.ToString(invariant));
                    break;
                default:
                    parts.Add("s:" + Convert.ToString(value, invariant));
                    break;
            }
        }
        return string.Join('\u001f', parts);
    }

    // Without trailing zeros: 2.50m and 2.5m alike.
    private static string Normal(decimal value) => (value / 1.000000000000000000000000000000000m).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Filters, sorts and pages, or groups and totals, records looked up by <paramref name="key"/>: a field's stored name, or its name in a joined query.</summary>
    private static MemoryQueryResult Run(ResolvedQuery resolved, IEnumerable<Func<string, object?>> records, Func<QueryField, string> key)
    {
        var matching = resolved.Filter is { } filter ? records.Where(Group(filter, key)) : records;

        if (resolved.Summarizes)
        {
            var summary = new QuerySummary(
                [.. resolved.Groups.Select(g => new SummaryGroup(key(g.Field), g.Bucket))],
                [.. resolved.Aggregates.Select(a => new SummaryAggregate(a.Function, a.Field is null ? null : key(a.Field)))],
                [.. resolved.Sort.Select(s => new SummarySort(resolved.Columns.ToList().IndexOf(s.Field), s.Descending))],
                resolved.Skip, resolved.Take);
            var (groups, count) = QuerySummarizer.Summarize(summary, matching);
            return new MemoryQueryResult(resolved.Columns, groups, count);
        }

        var all = matching.ToList();
        IEnumerable<Func<string, object?>> ordered = all;
        if (resolved.Sort.Count > 0)
        {
            IOrderedEnumerable<Func<string, object?>>? sorted = null;
            foreach (var (field, descending) in resolved.Sort)
            {
                var name = key(field);
                sorted = sorted is null
                    ? descending ? all.OrderByDescending(r => r(name), Comparer) : all.OrderBy(r => r(name), Comparer)
                    : descending ? sorted.ThenByDescending(r => r(name), Comparer) : sorted.ThenBy(r => r(name), Comparer);
            }
            ordered = sorted!;
        }
        IEnumerable<Func<string, object?>> page = ordered.Skip(resolved.Skip);
        if (resolved.Take is { } take)
            page = page.Take(take);
        var rows = page.Select(r => resolved.Columns.Select(c => r(key(c))).ToArray()).ToList();
        return new MemoryQueryResult(resolved.Columns, rows, all.Count);
    }

    private static readonly IComparer<object?> Comparer = Comparer<object?>.Create(QuerySummarizer.Compare);

    private static Func<Func<string, object?>, bool> Group(ResolvedGroup group, Func<QueryField, string> key)
    {
        var parts = group.Children.Select(child => child switch
        {
            ResolvedGroup nested => Group(nested, key),
            ResolvedCondition condition => Condition(condition, key),
            _ => throw new QueryException("Unknown filter.")
        }).ToList();
        if (parts.Count == 0)
            return _ => true;
        return group.Logic == FilterLogic.And
            ? record => parts.All(p => p(record))
            : record => parts.Any(p => p(record));
    }

    private static Func<Func<string, object?>, bool> Condition(ResolvedCondition condition, Func<QueryField, string> key)
    {
        var name = key(condition.Field);
        var values = condition.Values;

        if (condition.Field.Type == QueryFieldType.Text)
        {
            var texts = values.Select(v => ((string)v).ToLowerInvariant()).ToList();
            Func<string, bool> test = condition.Operator switch
            {
                FilterOperator.Equals => t => t == texts[0],
                FilterOperator.NotEquals => t => t != texts[0],
                FilterOperator.Contains => t => t.Contains(texts[0], StringComparison.Ordinal),
                FilterOperator.NotContains => t => !t.Contains(texts[0], StringComparison.Ordinal),
                FilterOperator.StartsWith => t => t.StartsWith(texts[0], StringComparison.Ordinal),
                FilterOperator.EndsWith => t => t.EndsWith(texts[0], StringComparison.Ordinal),
                FilterOperator.In => texts.Contains,
                FilterOperator.NotIn => t => !texts.Contains(t),
                FilterOperator.IsEmpty or FilterOperator.IsNotEmpty => _ => true,
                _ => throw new QueryException($"{condition.Field.Name} can't use {condition.Operator}.")
            };
            return condition.Operator switch
            {
                FilterOperator.IsEmpty => r => string.IsNullOrEmpty(Text(r(name))),
                FilterOperator.IsNotEmpty => r => !string.IsNullOrEmpty(Text(r(name))),
                _ => r => Text(r(name)) is { } text && test(text.ToLowerInvariant())
            };
        }

        int Compare(object value, int index) => QuerySummarizer.Compare(value, values[index]);
        Func<object, bool> check = condition.Operator switch
        {
            FilterOperator.Equals => v => Compare(v, 0) == 0,
            FilterOperator.NotEquals => v => Compare(v, 0) != 0,
            FilterOperator.GreaterThan => v => Compare(v, 0) > 0,
            FilterOperator.GreaterThanOrEqual => v => Compare(v, 0) >= 0,
            FilterOperator.LessThan => v => Compare(v, 0) < 0,
            FilterOperator.LessThanOrEqual => v => Compare(v, 0) <= 0,
            FilterOperator.Between => v => Compare(v, 0) >= 0 && Compare(v, 1) <= 0,
            FilterOperator.In => v => values.Select((_, i) => i).Any(i => Compare(v, i) == 0),
            FilterOperator.NotIn => v => !values.Select((_, i) => i).Any(i => Compare(v, i) == 0),
            FilterOperator.IsEmpty or FilterOperator.IsNotEmpty => _ => true,
            _ => throw new QueryException($"{condition.Field.Name} can't use {condition.Operator}.")
        };
        return condition.Operator switch
        {
            FilterOperator.IsEmpty => r => r(name) is null,
            FilterOperator.IsNotEmpty => r => r(name) is not null,
            _ => r => r(name) is { } value && check(value)
        };
    }

    private static string? Text(object? value) => value as string ?? value?.ToString();
}
