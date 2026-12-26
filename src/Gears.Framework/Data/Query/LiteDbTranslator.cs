using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gears.Data.Query;

/// <summary>
/// Writes a query in LiteDB's SQL-like language (<c>SELECT … FROM … WHERE …</c>), which
/// <c>LiteDatabase.Execute</c> runs. The command uses parameters (<c>@p0</c>…, from a
/// <c>BsonDocument</c>); the display text writes values with LiteDB's functions
/// (<c>OBJECTID('…')</c>, <c>DATETIME('…')</c>, …).
/// </summary>
/// <remarks>
/// LiteDB has no <c>NOT</c>, so negations are written as <c>!=</c> and <c>INDEXOF(…) = -1</c>.
/// Text matching lower-cases both sides. LiteDB sorts by one expression, so further sort keys are
/// dropped with a warning. Parameter values are left as .NET values: the runner converts them to
/// <c>BsonValue</c>s (a <see cref="QueryKey"/> becomes an ObjectId, a <see cref="DateOnly"/> a date).
/// LiteDB groups by one expression only, so a summarizing query selects the matching documents and
/// the runner groups and totals them (<see cref="TranslatedQuery.Summary"/>, <see cref="QuerySummarizer"/>).
/// </remarks>
internal static class LiteDbTranslator
{
    private static readonly Regex SimpleName = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    public static TranslatedQuery Translate(ResolvedQuery query)
    {
        var warnings = new List<string>();
        var where = new Writer();
        if (query.Filter is not null)
            WriteGroup(where, query.Filter, top: true);

        var collection = SimpleName.IsMatch(query.Source.StoredName) ? query.Source.StoredName : "[" + query.Source.StoredName + "]";
        if (query.Summarizes)
            return Summarize(query, collection, where);
        var columns = query.Columns.Count == query.Source.Fields.Count ? "$" : string.Join(", ", query.Columns.Select(c => Path(c.StoredName)));
        string? orderBy = null;
        if (query.Sort.Count > 0)
        {
            var (field, descending) = query.Sort[0];
            orderBy = Path(field.StoredName) + (descending ? " DESC" : "");
            if (query.Sort.Count > 1)
                warnings.Add($"LiteDB sorts by one field; only {field.Name} is used.");
        }
        var paging = string.Join(" ", new[] { query.Take is { } take ? $"LIMIT {take}" : null, query.Skip > 0 ? $"OFFSET {query.Skip}" : null }.Where(s => s is not null));

        string Build(string? whereText, string separator) => string.Join(separator, new[]
        {
            $"SELECT {columns}", $"FROM {collection}", whereText is null ? null : "WHERE " + whereText,
            orderBy is null ? null : "ORDER BY " + orderBy, paging
        }.Where(s => !string.IsNullOrEmpty(s)));

        var whereCommand = query.Filter is null ? null : where.Command;
        return new TranslatedQuery
        {
            Dialect = QueryDialect.LiteDb,
            Text = Build(query.Filter is null ? null : where.Display, "\n"),
            Columns = query.Columns,
            Warnings = warnings,
            Command = new CommandSpec(
                Build(whereCommand, " "),
                string.Join(" ", new[] { "SELECT COUNT(*)", $"FROM {collection}", whereCommand is null ? null : "WHERE " + whereCommand }.Where(s => s is not null)),
                where.Parameters, whereCommand, orderBy)
        };
    }

    /// <summary>
    /// A joined query: LiteDB can't join, so each collection is read whole, and the runner joins,
    /// filters, sorts and pages (or groups and totals) the records in memory
    /// (<see cref="TranslatedQuery.Joined"/>). The text lists the reads.
    /// </summary>
    public static TranslatedQuery Joined(ResolvedQuery query, QueryModel model, IReadOnlyCollection<QuerySource> sources)
    {
        var used = new[] { query.Source }.Concat(query.Joins.Select(j => j.Source)).DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var reads = used.Select(s => new JoinedRead(s.Name, s.StoredName)).ToList();
        string Collection(string name) => SimpleName.IsMatch(name) ? name : "[" + name + "]";
        return new TranslatedQuery
        {
            Dialect = QueryDialect.LiteDb,
            Text = string.Join("\n", reads.Select(r => $"SELECT $ FROM {Collection(r.Collection)}")),
            Columns = query.Columns,
            Warnings = ["LiteDB doesn't join: Gears reads each collection and joins them in memory."],
            Joined = new JoinedReads(model, [.. sources], reads)
        };
    }

    private static TranslatedQuery Summarize(ResolvedQuery query, string collection, Writer where)
    {
        // Only the fields the groups and totals use.
        var fields = query.Groups.Select(g => g.Field).Concat(query.Aggregates.Select(a => a.Field)).OfType<QueryField>().Distinct().ToList();
        var columns = fields.Count == 0 ? "$._id" : string.Join(", ", fields.Select(f => Path(f.StoredName)));
        string Build(string? whereText, string separator) => string.Join(separator, new[]
        {
            $"SELECT {columns}", $"FROM {collection}", whereText is null ? null : "WHERE " + whereText
        }.Where(s => s is not null));
        var whereCommand = query.Filter is null ? null : where.Command;
        var summary = new QuerySummary(
            [.. query.Groups.Select(g => new SummaryGroup(g.Field.StoredName, g.Bucket))],
            [.. query.Aggregates.Select(a => new SummaryAggregate(a.Function, a.Field?.StoredName))],
            [.. query.Sort.Select(s => new SummarySort(query.Columns.ToList().IndexOf(s.Field), s.Descending))],
            query.Skip, query.Take);
        return new TranslatedQuery
        {
            Dialect = QueryDialect.LiteDb,
            Text = Build(query.Filter is null ? null : where.Display, "\n"),
            Columns = query.Columns,
            Warnings = ["LiteDB can't group by more than one value, so Gears groups and totals the matching documents itself."],
            Command = new CommandSpec(
                Build(whereCommand, " "),
                string.Join(" ", new[] { "SELECT COUNT(*)", $"FROM {collection}", whereCommand is null ? null : "WHERE " + whereCommand }.Where(s => s is not null)),
                where.Parameters, whereCommand, null),
            Summary = summary
        };
    }

    private static void WriteGroup(Writer w, ResolvedGroup group, bool top)
    {
        var parenthesize = !top && group.Children.Count > 1;
        if (parenthesize)
            w.Append("(");
        for (var i = 0; i < group.Children.Count; i++)
        {
            if (i > 0)
                w.Append(group.Logic == FilterLogic.And ? " AND " : " OR ");
            if (group.Children[i] is ResolvedGroup nested)
                WriteGroup(w, nested, top: false);
            else
                WriteCondition(w, (ResolvedCondition)group.Children[i]);
        }
        if (parenthesize)
            w.Append(")");
    }

    private static void WriteCondition(Writer w, ResolvedCondition c)
    {
        var path = Path(c.Field.StoredName);
        string Lowered() => ((string)c.Values[0]).ToLowerInvariant();
        switch (c.Operator)
        {
            case FilterOperator.Equals: w.Append($"{path} = ").Value(c.Values[0]); break;
            case FilterOperator.NotEquals: w.Append($"{path} != ").Value(c.Values[0]); break;
            case FilterOperator.GreaterThan: w.Append($"{path} > ").Value(c.Values[0]); break;
            case FilterOperator.GreaterThanOrEqual: w.Append($"{path} >= ").Value(c.Values[0]); break;
            case FilterOperator.LessThan: w.Append($"{path} < ").Value(c.Values[0]); break;
            case FilterOperator.LessThanOrEqual: w.Append($"{path} <= ").Value(c.Values[0]); break;
            case FilterOperator.Between:
                w.Append($"{path} BETWEEN ").Value(c.Values[0]).Append(" AND ").Value(c.Values[1]);
                break;
            case FilterOperator.In:
                w.Append($"{path} IN [");
                for (var i = 0; i < c.Values.Count; i++)
                {
                    if (i > 0)
                        w.Append(", ");
                    w.Value(c.Values[i]);
                }
                w.Append("]");
                break;
            case FilterOperator.NotIn:
                w.Append("(");
                for (var i = 0; i < c.Values.Count; i++)
                {
                    if (i > 0)
                        w.Append(" AND ");
                    w.Append($"{path} != ").Value(c.Values[i]);
                }
                w.Append(")");
                break;
            case FilterOperator.Contains:
                w.Append($"INDEXOF(LOWER({path}), ").Value(Lowered()).Append(") >= 0");
                break;
            case FilterOperator.NotContains:
                w.Append($"INDEXOF(LOWER({path}), ").Value(Lowered()).Append(") = -1");
                break;
            case FilterOperator.StartsWith:
                w.Append($"INDEXOF(LOWER({path}), ").Value(Lowered()).Append(") = 0");
                break;
            case FilterOperator.EndsWith:
                // The text's last n characters, lower-cased, are the suffix.
                w.Append($"SUBSTRING(LOWER({path}), LENGTH({path}) - ").Value((long)Lowered().Length).Append(") = ").Value(Lowered());
                break;
            case FilterOperator.IsEmpty:
                w.Append(c.Field.Type == QueryFieldType.Text ? $"({path} = null OR {path} = '')" : $"{path} = null");
                break;
            case FilterOperator.IsNotEmpty:
                w.Append(c.Field.Type == QueryFieldType.Text ? $"({path} != null AND {path} != '')" : $"{path} != null");
                break;
        }
    }

    private static string Path(string name) => SimpleName.IsMatch(name) ? "$." + name : "$.['" + name.Replace("'", "\\'") + "']";

    /// <summary>A value written with LiteDB's literal syntax and functions.</summary>
    internal static string Literal(object value) => value switch
    {
        string s => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'",
        bool b => b ? "true" : "false",
        long or int or double => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture),
        decimal m => $"DECIMAL('{m.ToString(CultureInfo.InvariantCulture)}')",
        DateTime dt => $"DATETIME('{dt.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)}')",
        DateOnly d => $"DATETIME('{d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}')",
        TimeOnly t => "'" + t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "'",
        Guid g => $"GUID('{g}')",
        QueryKey key => $"OBJECTID('{key.Hex}')",
        _ => "'" + value + "'"
    };

    private sealed class Writer
    {
        private readonly StringBuilder _command = new();
        private readonly StringBuilder _display = new();
        private readonly List<QueryParameter> _parameters = [];

        public string Command => _command.ToString();
        public string Display => _display.ToString();
        public IReadOnlyList<QueryParameter> Parameters => _parameters;

        public Writer Append(string text)
        {
            _command.Append(text);
            _display.Append(text);
            return this;
        }

        public Writer Value(object value)
        {
            var name = "p" + _parameters.Count;
            _parameters.Add(new QueryParameter(name, value));
            _command.Append('@').Append(name);
            _display.Append(Literal(value));
            return this;
        }
    }
}
