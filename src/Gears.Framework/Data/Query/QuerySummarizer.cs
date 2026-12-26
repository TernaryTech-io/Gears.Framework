using System.Globalization;

namespace Gears.Data.Query;

/// <summary>What a summarizing query groups and totals, by stored names, for <see cref="QuerySummarizer"/>.</summary>
/// <param name="Groups">The fields grouped by, in column order.</param>
/// <param name="Aggregates">The totals, in column order after the groups.</param>
/// <param name="Sort">The order, by column index.</param>
/// <param name="Skip">Groups to skip.</param>
/// <param name="Take">The most groups to return, or <see langword="null"/>.</param>
public sealed record QuerySummary(IReadOnlyList<SummaryGroup> Groups, IReadOnlyList<SummaryAggregate> Aggregates, IReadOnlyList<SummarySort> Sort, int Skip, int? Take);

/// <summary>A field a <see cref="QuerySummary"/> groups by.</summary>
/// <param name="StoredName">The field in the records.</param>
/// <param name="Bucket">For dates: the year, month or day, as text.</param>
public sealed record SummaryGroup(string StoredName, DateBucket? Bucket);

/// <summary>A total of a <see cref="QuerySummary"/>.</summary>
/// <param name="Function">What to work out.</param>
/// <param name="StoredName">The field in the records; <see langword="null"/> to count records.</param>
public sealed record SummaryAggregate(AggregateFunction Function, string? StoredName);

/// <summary>A sort key of a <see cref="QuerySummary"/>.</summary>
/// <param name="Column">The result column's index.</param>
/// <param name="Descending">Largest first.</param>
public sealed record SummarySort(int Column, bool Descending);

/// <summary>
/// Groups and totals records in memory, for databases whose query language can't (LiteDB). Values
/// are .NET values: numbers (whole numbers, decimals, doubles), dates, text and so on.
/// </summary>
public static class QuerySummarizer
{
    /// <summary>The rows (groups' values, then totals) after sorting and paging, and how many groups there are.</summary>
    /// <param name="summary">What to group and total.</param>
    /// <param name="records">The matching records: each a lookup of a stored name's value.</param>
    public static (IReadOnlyList<object?[]> Rows, long Total) Summarize(QuerySummary summary, IEnumerable<Func<string, object?>> records)
    {
        var groups = new Dictionary<GroupKey, Accumulator[]>();
        var order = new List<GroupKey>();
        foreach (var record in records)
        {
            var key = new GroupKey([.. summary.Groups.Select(g => Bucket(record(g.StoredName), g.Bucket))]);
            if (!groups.TryGetValue(key, out var totals))
            {
                totals = [.. summary.Aggregates.Select(a => new Accumulator(a.Function))];
                groups[key] = totals;
                order.Add(key);
            }
            for (var i = 0; i < totals.Length; i++)
                totals[i].Add(summary.Aggregates[i].StoredName is { } name ? record(name) : true);
        }
        // Without groups there's one row, even with no records (a count of 0).
        if (summary.Groups.Count == 0 && order.Count == 0)
        {
            var empty = new GroupKey([]);
            groups[empty] = [.. summary.Aggregates.Select(a => new Accumulator(a.Function))];
            order.Add(empty);
        }

        IEnumerable<object?[]> rows = order.Select(k => (object?[])[.. k.Values, .. groups[k].Select(a => a.Result)]);
        if (summary.Sort.Count > 0)
        {
            var sorted = rows.OrderBy(r => r, new RowComparer(summary.Sort));
            rows = sorted;
        }
        var all = rows.ToList();
        IEnumerable<object?[]> page = all.Skip(summary.Skip);
        if (summary.Take is { } take)
            page = page.Take(take);
        return (page.ToList(), all.Count);
    }

    private static object? Bucket(object? value, DateBucket? bucket)
    {
        if (bucket is null || value is null)
            return value;
        var date = value switch
        {
            DateTime dt => dt,
            DateOnly d => d.ToDateTime(TimeOnly.MinValue),
            DateTimeOffset o => o.UtcDateTime,
            _ => DateTime.Parse(value.ToString()!, CultureInfo.InvariantCulture)
        };
        return date.ToString(bucket switch { DateBucket.Year => "yyyy", DateBucket.Month => "yyyy-MM", _ => "yyyy-MM-dd" }, CultureInfo.InvariantCulture);
    }

    internal static int Compare(object? a, object? b)
    {
        if (a is null || b is null)
            return a is null ? b is null ? 0 : -1 : 1;
        if (IsNumber(a) && IsNumber(b))
            return a is double || b is double ? Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture))
                : Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
        if (a is IComparable comparable && a.GetType() == b.GetType())
            return comparable.CompareTo(b);
        // A date read as a date and time (LiteDB keeps a date as its midnight) against a date: by the date.
        if (a is DateTime at && b is DateOnly bd)
            return DateOnly.FromDateTime(at).CompareTo(bd);
        if (a is DateOnly ad && b is DateTime bt)
            return ad.CompareTo(DateOnly.FromDateTime(bt));
        return string.CompareOrdinal(a.ToString(), b.ToString());
    }

    private static bool IsNumber(object value) => value is int or long or short or byte or decimal or double or float;

    private sealed class RowComparer(IReadOnlyList<SummarySort> sort) : IComparer<object?[]>
    {
        public int Compare(object?[]? x, object?[]? y)
        {
            foreach (var key in sort)
            {
                var result = QuerySummarizer.Compare(x![key.Column], y![key.Column]);
                if (result != 0)
                    return key.Descending ? -result : result;
            }
            return 0;
        }
    }

    private sealed class GroupKey(object?[] values) : IEquatable<GroupKey>
    {
        public object?[] Values { get; } = values;

        public bool Equals(GroupKey? other) => other is not null && Values.Length == other.Values.Length
            && Values.Zip(other.Values).All(p => QuerySummarizer.Compare(p.First, p.Second) == 0);

        public override bool Equals(object? obj) => Equals(obj as GroupKey);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in Values)
                hash.Add(value is null ? 0 : IsNumber(value) ? Convert.ToDouble(value, CultureInfo.InvariantCulture).GetHashCode() : value.GetHashCode());
            return hash.ToHashCode();
        }
    }

    /// <summary>One total, built up value by value.</summary>
    private sealed class Accumulator(AggregateFunction function)
    {
        private long _count;
        private decimal _sum;
        private double _doubleSum;
        private bool _doubles;
        private bool _wholes = true;
        private object? _extreme;

        public void Add(object? value)
        {
            if (value is null)
                return;
            _count++;
            switch (function)
            {
                case AggregateFunction.Sum or AggregateFunction.Average when value is double or float:
                    _doubles = true;
                    _wholes = false;
                    _doubleSum += Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    break;
                case AggregateFunction.Sum or AggregateFunction.Average:
                    _wholes &= value is int or long or short or byte;
                    _sum += Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    break;
                case AggregateFunction.Minimum when _extreme is null || QuerySummarizer.Compare(value, _extreme) < 0:
                case AggregateFunction.Maximum when _extreme is null || QuerySummarizer.Compare(value, _extreme) > 0:
                    _extreme = value;
                    break;
            }
        }

        public object? Result => function switch
        {
            AggregateFunction.Count => _count,
            AggregateFunction.Sum when _count == 0 => null,
            AggregateFunction.Sum when _doubles => _doubleSum + (double)_sum,
            AggregateFunction.Sum when _wholes => (long)_sum,
            AggregateFunction.Sum => _sum,
            AggregateFunction.Average when _count == 0 => null,
            AggregateFunction.Average when _doubles || _wholes => (_doubleSum + (double)_sum) / _count,
            AggregateFunction.Average => _sum / _count,
            _ => _extreme
        };
    }
}
