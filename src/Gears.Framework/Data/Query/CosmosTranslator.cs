using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gears.Data.Query;

/// <summary>
/// Writes Cosmos DB for NoSQL SQL. Every query selects from the container alias <c>c</c>;
/// the runner uses the source's stored name to select the container.
/// </summary>
internal static class CosmosTranslator
{
    private static readonly Regex SimpleName = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    public static TranslatedQuery Translate(ResolvedQuery query)
    {
        var writer = new Writer();
        if (query.Filter is not null)
            WriteGroup(writer, query.Filter, top: true);

        if (query.Summarizes)
            return Summarize(query, writer);

        var columns = string.Join(", ", query.Columns.Select(Column));
        var orderBy = query.Sort.Count == 0
            ? null
            : "ORDER BY " + string.Join(", ", query.Sort.Select(sort =>
                Path(sort.Field.StoredName) + (sort.Descending ? " DESC" : "")));
        var paging = Paging(query);
        string Build(string? where, string separator)
            => string.Join(separator, new[]
            {
                $"SELECT {columns}",
                "FROM c",
                where is null ? null : "WHERE " + where,
                orderBy,
                paging
            }.Where(value => !string.IsNullOrEmpty(value)));

        var commandWhere = query.Filter is null ? null : writer.Command;
        return new TranslatedQuery
        {
            Dialect = QueryDialect.Cosmos,
            Text = Build(query.Filter is null ? null : writer.Display, "\n"),
            Columns = query.Columns,
            Warnings = query.Skip > 0
                ? ["Cosmos DB OFFSET/LIMIT pages use request units proportional to the offset."]
                : [],
            Command = new CommandSpec(
                Build(commandWhere, " "),
                string.Join(" ", new[]
                {
                    "SELECT VALUE COUNT(1)",
                    "FROM c",
                    commandWhere is null ? null : "WHERE " + commandWhere
                }.Where(value => !string.IsNullOrEmpty(value))),
                writer.Parameters)
        };
    }

    public static TranslatedQuery Joined(ResolvedQuery query, QueryModel model, IReadOnlyCollection<QuerySource> sources)
    {
        var used = new[] { query.Source }
            .Concat(query.Joins.Select(join => join.Source))
            .DistinctBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new TranslatedQuery
        {
            Dialect = QueryDialect.Cosmos,
            Text = string.Join("\n", used.Select(source => $"SELECT * FROM {source.StoredName}")),
            Columns = query.Columns,
            Warnings = ["Cosmos DB doesn't join containers: Gears.Data reads each container and joins the documents in memory."],
            Joined = new JoinedReads(
                model,
                [.. sources],
                used.Select(source => new JoinedRead(source.Name, source.StoredName)).ToList())
        };
    }

    private static TranslatedQuery Summarize(ResolvedQuery query, Writer writer)
    {
        var groups = query.Groups
            .Select(group => GroupExpression(group) + " AS " + Alias(group.Output.Name))
            .ToList();
        var aggregates = query.Aggregates
            .Select(aggregate => AggregateExpression(aggregate) + " AS " + Alias(aggregate.Output.Name))
            .ToList();
        var groupBy = query.Groups.Count == 0
            ? null
            : "GROUP BY " + string.Join(", ", query.Groups.Select(GroupExpression));
        var orderBy = query.Sort.Count == 0
            ? null
            : "ORDER BY " + string.Join(", ", query.Sort.Select(sort =>
                Alias(sort.Field.Name) + (sort.Descending ? " DESC" : "")));
        var paging = Paging(query);
        string Build(string? where, string separator, bool ordered)
            => string.Join(separator, new[]
            {
                "SELECT " + string.Join(", ", groups.Concat(aggregates)),
                "FROM c",
                where is null ? null : "WHERE " + where,
                groupBy,
                ordered ? orderBy : null,
                ordered ? paging : null
            }.Where(value => !string.IsNullOrEmpty(value)));

        var commandWhere = query.Filter is null ? null : writer.Command;
        var unpaged = Build(commandWhere, " ", ordered: false);
        return new TranslatedQuery
        {
            Dialect = QueryDialect.Cosmos,
            Text = Build(query.Filter is null ? null : writer.Display, "\n", ordered: true),
            Columns = query.Columns,
            Command = new CommandSpec(
                Build(commandWhere, " ", ordered: true),
                $"SELECT VALUE COUNT(1) FROM ({unpaged}) AS grouped",
                writer.Parameters)
        };
    }

    private static string AggregateExpression(ResolvedAggregate aggregate)
    {
        if (aggregate.Field is null)
            return "COUNT(1)";
        var path = Path(aggregate.Field.StoredName);
        return aggregate.Function switch
        {
            AggregateFunction.Count => $"COUNT({path})",
            AggregateFunction.Sum => $"SUM({path})",
            AggregateFunction.Average => $"AVG({path})",
            AggregateFunction.Minimum => $"MIN({path})",
            _ => $"MAX({path})"
        };
    }

    private static string GroupExpression(ResolvedGroupBy group)
    {
        var path = Path(group.Field.StoredName);
        if (group.Bucket is not { } bucket)
            return path;
        var length = bucket switch
        {
            DateBucket.Year => 4,
            DateBucket.Month => 7,
            _ => 10
        };
        return $"SUBSTRING({path}, 0, {length})";
    }

    private static string Column(QueryField field)
    {
        var path = Path(field.StoredName);
        return field.StoredName == field.Name
            ? path
            : $"{path} AS {Alias(field.Name)}";
    }

    private static void WriteGroup(Writer writer, ResolvedGroup group, bool top)
    {
        var parenthesize = !top && group.Children.Count > 1;
        if (parenthesize)
            writer.Append("(");
        for (var i = 0; i < group.Children.Count; i++)
        {
            if (i > 0)
                writer.Append(group.Logic == FilterLogic.And ? " AND " : " OR ");
            if (group.Children[i] is ResolvedGroup nested)
                WriteGroup(writer, nested, top: false);
            else
                WriteCondition(writer, (ResolvedCondition)group.Children[i]);
        }
        if (parenthesize)
            writer.Append(")");
    }

    private static void WriteCondition(Writer writer, ResolvedCondition condition)
    {
        var path = Path(condition.Field.StoredName);
        switch (condition.Operator)
        {
            case FilterOperator.Equals:
                writer.Append(path + " = ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.NotEquals:
                writer.Append(path + " != ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.GreaterThan:
                writer.Append(path + " > ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.GreaterThanOrEqual:
                writer.Append(path + " >= ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.LessThan:
                writer.Append(path + " < ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.LessThanOrEqual:
                writer.Append(path + " <= ").Value(condition.Field, condition.Values[0]);
                break;
            case FilterOperator.Between:
                writer.Append(path + " BETWEEN ").Value(condition.Field, condition.Values[0])
                    .Append(" AND ").Value(condition.Field, condition.Values[1]);
                break;
            case FilterOperator.In:
            case FilterOperator.NotIn:
                writer.Append(path)
                    .Append(condition.Operator == FilterOperator.In ? " IN (" : " NOT IN (");
                for (var i = 0; i < condition.Values.Count; i++)
                {
                    if (i > 0)
                        writer.Append(", ");
                    writer.Value(condition.Field, condition.Values[i]);
                }
                writer.Append(")");
                break;
            case FilterOperator.Contains:
            case FilterOperator.NotContains:
                writer.Append(condition.Operator == FilterOperator.NotContains ? "NOT " : "")
                    .Append($"CONTAINS({path}, ")
                    .Value(condition.Field, condition.Values[0])
                    .Append(", true)");
                break;
            case FilterOperator.StartsWith:
                writer.Append($"STARTSWITH({path}, ")
                    .Value(condition.Field, condition.Values[0])
                    .Append(", true)");
                break;
            case FilterOperator.EndsWith:
                writer.Append($"ENDSWITH({path}, ")
                    .Value(condition.Field, condition.Values[0])
                    .Append(", true)");
                break;
            case FilterOperator.IsEmpty:
                writer.Append(condition.Field.Type == QueryFieldType.Text
                    ? $"(NOT IS_DEFINED({path}) OR {path} = null OR {path} = \"\")"
                    : $"(NOT IS_DEFINED({path}) OR {path} = null)");
                break;
            case FilterOperator.IsNotEmpty:
                writer.Append(condition.Field.Type == QueryFieldType.Text
                    ? $"(IS_DEFINED({path}) AND {path} != null AND {path} != \"\")"
                    : $"(IS_DEFINED({path}) AND {path} != null)");
                break;
        }
    }

    private static string? Paging(ResolvedQuery query)
    {
        if (query.Take is null && query.Skip == 0)
            return null;
        var limit = query.Take ?? int.MaxValue;
        return $"OFFSET {query.Skip} LIMIT {limit}";
    }

    private static string Path(string name)
        => SimpleName.IsMatch(name) ? "c." + name : "c[" + JsonSerializer.Serialize(name) + "]";

    private static string Alias(string name)
        => SimpleName.IsMatch(name) ? name : "[" + JsonSerializer.Serialize(name) + "]";

    private static object? Stored(object value) => value switch
    {
        QueryKey key => key.Hex,
        DateTime date => StoredDateTime(date),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        Guid guid => guid.ToString(),
        _ => value
    };

    /// <summary>
    /// A date and time as <c>Gears.Data.Cosmos</c> stores one: fixed-width UTC ISO 8601
    /// (<c>2026-11-26T10:00:00.0000000Z</c>), so equality and ranges compare correctly as text.
    /// Values without a kind are taken as UTC, as the data source does; values with an offset
    /// are converted to UTC.
    /// </summary>
    private static string StoredDateTime(DateTime date)
    {
        var utc = date.Kind == DateTimeKind.Local
            ? date.ToUniversalTime()
            : DateTime.SpecifyKind(date, DateTimeKind.Utc);
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
    }

    private static string Literal(object? value) => value switch
    {
        null => "null",
        bool boolean => boolean ? "true" : "false",
        string text => JsonSerializer.Serialize(text),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value)
    };

    private sealed class Writer
    {
        private readonly StringBuilder _command = new();
        private readonly StringBuilder _display = new();
        private readonly List<QueryParameter> _parameters = [];

        public string Command => _command.ToString();
        public string Display => _display.ToString();
        public IReadOnlyList<QueryParameter> Parameters => _parameters;

        public Writer Append(string value)
        {
            _command.Append(value);
            _display.Append(value);
            return this;
        }

        public Writer Value(QueryField field, object value)
        {
            var stored = Stored(value);
            var name = "p" + _parameters.Count;
            _parameters.Add(new QueryParameter(name, stored));
            _command.Append('@').Append(name);
            _display.Append(Literal(stored));
            return this;
        }
    }
}
