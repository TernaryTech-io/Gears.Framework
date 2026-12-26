using System.Globalization;
using System.Text;

namespace Gears.Data.Query;

/// <summary>
/// Writes a query as SQL for PostgreSQL, SQL Server, MySQL, SQLite or Snowflake. The command uses
/// parameters (<c>@p0</c>…, <c>:p0</c> on Snowflake); the display text writes the same values as literals.
/// </summary>
/// <remarks>
/// Values are converted to what each provider stores through Gears.Data and EF Core:
/// <list type="bullet">
/// <item>Keys are bytes, except on PostgreSQL (lower-case hex text).</item>
/// <item>SQLite keeps decimals, dates, times and GUIDs as text. Decimals are compared and sorted
/// as <c>CAST(… AS REAL)</c>; dates and times are compared as text in EF's format.</item>
/// <item>PostgreSQL dates and times are UTC (<c>timestamp with time zone</c>).</item>
/// </list>
/// Text matching ignores case: <c>ILIKE</c> on PostgreSQL and Snowflake, <c>LIKE</c> elsewhere
/// (case-insensitive under the default collations), escaped with <c>!</c>.
/// A summarizing query is a <c>GROUP BY</c>; dates grouped by year, month or day become text
/// (<c>2026-11</c>), and its count is of the groups.
/// </remarks>
internal static class SqlTranslator
{
    private const char Escape = '!';

    public static TranslatedQuery Translate(ResolvedQuery query, QueryDialect dialect)
    {
        // The joins' own conditions and the filter share the parameters.
        List<QueryParameter> parameters = [];
        var from = From(dialect, query, parameters);
        var where = new SqlWriter(dialect, query, parameters);
        if (query.Filter is not null)
        {
            where.Append("WHERE ");
            WriteGroup(where, query.Filter, top: true);
        }

        if (query.Summarizes)
            return Summarize(query, dialect, from, where);

        var columns = string.Join(", ", query.Columns.Select(c => Column(dialect, query, c)));
        var orderBy = query.Sort.Count == 0
            ? null
            : "ORDER BY " + string.Join(", ", query.Sort.Select(s => CompareExpression(dialect, query, s.Field) + (s.Descending ? " DESC" : "")));
        var paging = Paging(dialect, query, orderBy is not null);
        // SQL Server pages only after ORDER BY; without a sort, order by nothing in particular.
        if (orderBy is null && paging is not null && dialect == QueryDialect.SqlServer)
            orderBy = "ORDER BY (SELECT NULL)";

        string Build(string whereText, string separator)
            => string.Join(separator, new[] { $"SELECT {columns}", string.Join(separator, from.For(separator)), whereText, orderBy, paging }.Where(s => !string.IsNullOrEmpty(s)));

        var select = Build(where.Command, " ");
        var count = string.Join(" ", new[] { "SELECT COUNT(*)", string.Join(" ", from.Command), where.Command }.Where(s => !string.IsNullOrEmpty(s)));
        return new TranslatedQuery
        {
            Dialect = dialect,
            Text = Build(where.Display, "\n"),
            Columns = query.Columns,
            Command = new CommandSpec(select, count, where.Parameters)
        };
    }

    private static TranslatedQuery Summarize(ResolvedQuery query, QueryDialect dialect, SqlFrom from, SqlWriter where)
    {
        var groups = query.Groups.Select(g => GroupExpression(dialect, query, g)).ToList();
        var columns = string.Join(", ", groups.Select((g, i) => $"{g} AS {Quote(dialect, query.Groups[i].Output.Name)}")
            .Concat(query.Aggregates.Select(a => $"{AggregateExpression(dialect, query, a)} AS {Quote(dialect, a.Output.Name)}")));
        var groupBy = groups.Count == 0 ? null : "GROUP BY " + string.Join(", ", groups);
        // Sorted by the result columns, by name.
        var orderBy = query.Sort.Count == 0
            ? null
            : "ORDER BY " + string.Join(", ", query.Sort.Select(s => Quote(dialect, s.Field.Name) + (s.Descending ? " DESC" : "")));
        var paging = Paging(dialect, query, orderBy is not null);
        if (orderBy is null && paging is not null && dialect == QueryDialect.SqlServer)
            orderBy = "ORDER BY (SELECT NULL)";

        string Build(string whereText, string separator, bool ordered = true)
            => string.Join(separator, new[] { $"SELECT {columns}", string.Join(separator, from.For(separator)), whereText, groupBy, ordered ? orderBy : null, ordered ? paging : null }
                .Where(s => !string.IsNullOrEmpty(s)));

        return new TranslatedQuery
        {
            Dialect = dialect,
            Text = Build(where.Display, "\n"),
            Columns = query.Columns,
            Command = new CommandSpec(Build(where.Command, " "), $"SELECT COUNT(*) FROM ({Build(where.Command, " ", ordered: false)}) {Quote(dialect, "g")}", where.Parameters)
        };
    }

    /// <summary>What a group keeps of its field: the value, or a date's year, month or day as text.</summary>
    private static string GroupExpression(QueryDialect dialect, ResolvedQuery query, ResolvedGroupBy group)
    {
        var column = ColumnOf(dialect, query, group.Field);
        if (group.Bucket is not { } bucket)
            return column;
        var length = bucket switch { DateBucket.Year => 4, DateBucket.Month => 7, _ => 10 };
        return dialect switch
        {
            // Dates and times are UTC (timestamp with time zone).
            QueryDialect.PostgreSql => group.Field.Type == QueryFieldType.DateTime
                ? $"to_char({column} AT TIME ZONE 'UTC', '{PostgresFormat(bucket)}')"
                : $"to_char({column}, '{PostgresFormat(bucket)}')",
            QueryDialect.Snowflake => $"TO_CHAR({column}, '{PostgresFormat(bucket)}')",
            QueryDialect.DuckDb => $"strftime({column}, '{DuckDbDateFormat(bucket)}')",
            QueryDialect.SqlServer => $"CONVERT(char({length}), {column}, 126)",
            QueryDialect.MySql => $"DATE_FORMAT({column}, '{bucket switch { DateBucket.Year => "%Y", DateBucket.Month => "%Y-%m", _ => "%Y-%m-%d" }}')",
            // SQLite keeps dates as text, yyyy-MM-dd first.
            _ => $"substr({column}, 1, {length})"
        };
    }

    private static string PostgresFormat(DateBucket bucket) => bucket switch { DateBucket.Year => "YYYY", DateBucket.Month => "YYYY-MM", _ => "YYYY-MM-DD" };
    private static string DuckDbDateFormat(DateBucket bucket) => bucket switch { DateBucket.Year => "%Y", DateBucket.Month => "%Y-%m", _ => "%Y-%m-%d" };

    private static string AggregateExpression(QueryDialect dialect, ResolvedQuery query, ResolvedAggregate aggregate)
    {
        if (aggregate.Field is not { } field)
            return "COUNT(*)";
        var value = CompareExpression(dialect, query, field);
        return aggregate.Function switch
        {
            AggregateFunction.Count => $"COUNT({ColumnOf(dialect, query, field)})",
            AggregateFunction.Sum => $"SUM({value})",
            // SQL Server averages whole numbers as whole numbers.
            AggregateFunction.Average when dialect == QueryDialect.SqlServer && field.Type == QueryFieldType.Integer => $"AVG(CAST({value} AS FLOAT))",
            AggregateFunction.Average => $"AVG({value})",
            AggregateFunction.Minimum => $"MIN({value})",
            _ => $"MAX({value})"
        };
    }

    private static void WriteGroup(SqlWriter w, ResolvedGroup group, bool top)
    {
        var parenthesize = !top && group.Children.Count > 1;
        if (parenthesize)
            w.Append("(");
        for (var i = 0; i < group.Children.Count; i++)
        {
            if (i > 0)
                w.Append(group.Logic == FilterLogic.And ? " AND " : " OR ");
            switch (group.Children[i])
            {
                case ResolvedGroup nested:
                    WriteGroup(w, nested, top: false);
                    break;
                case ResolvedCondition condition:
                    WriteCondition(w, condition);
                    break;
            }
        }
        if (parenthesize)
            w.Append(")");
    }

    private static void WriteCondition(SqlWriter w, ResolvedCondition c)
    {
        var dialect = w.Dialect;
        var column = ColumnOf(dialect, w.Query, c.Field);
        var compared = CompareExpression(dialect, w.Query, c.Field);
        var like = dialect is QueryDialect.PostgreSql or QueryDialect.Snowflake or QueryDialect.DuckDb ? "ILIKE" : "LIKE";
        switch (c.Operator)
        {
            case FilterOperator.Equals:
                w.Append($"{compared} = ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.NotEquals:
                w.Append($"{compared} <> ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.GreaterThan:
                w.Append($"{compared} > ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.GreaterThanOrEqual:
                w.Append($"{compared} >= ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.LessThan:
                w.Append($"{compared} < ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.LessThanOrEqual:
                w.Append($"{compared} <= ").Value(c.Field, c.Values[0]);
                break;
            case FilterOperator.Between:
                w.Append($"{compared} BETWEEN ").Value(c.Field, c.Values[0]).Append(" AND ").Value(c.Field, c.Values[1]);
                break;
            case FilterOperator.In:
            case FilterOperator.NotIn:
                w.Append(compared).Append(c.Operator == FilterOperator.In ? " IN (" : " NOT IN (");
                for (var i = 0; i < c.Values.Count; i++)
                {
                    if (i > 0)
                        w.Append(", ");
                    w.Value(c.Field, c.Values[i]);
                }
                w.Append(")");
                break;
            case FilterOperator.Contains:
            case FilterOperator.NotContains:
            case FilterOperator.StartsWith:
            case FilterOperator.EndsWith:
                var text = EscapeLike((string)c.Values[0]);
                var pattern = c.Operator switch
                {
                    FilterOperator.StartsWith => text + "%",
                    FilterOperator.EndsWith => "%" + text,
                    _ => "%" + text + "%"
                };
                w.Append(column).Append(c.Operator == FilterOperator.NotContains ? $" NOT {like} " : $" {like} ")
                    .Value(c.Field, pattern).Append($" ESCAPE '{Escape}'");
                break;
            case FilterOperator.IsEmpty:
                w.Append(c.Field.Type == QueryFieldType.Text ? $"({column} IS NULL OR {column} = '')" : $"{column} IS NULL");
                break;
            case FilterOperator.IsNotEmpty:
                w.Append(c.Field.Type == QueryFieldType.Text ? $"({column} IS NOT NULL AND {column} <> '')" : $"{column} IS NOT NULL");
                break;
        }
    }

    private static string EscapeLike(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '%' or '_' or Escape)
                builder.Append(Escape);
            builder.Append(ch);
        }
        return builder.ToString();
    }

    private static string? Paging(QueryDialect dialect, ResolvedQuery query, bool ordered)
    {
        if (query.Take is null && query.Skip == 0)
            return null;
        return dialect switch
        {
            QueryDialect.SqlServer => $"OFFSET {query.Skip} ROWS" + (query.Take is { } t ? $" FETCH NEXT {t} ROWS ONLY" : ""),
            // MySQL and SQLite need a LIMIT before OFFSET; the largest value means "no limit".
            QueryDialect.MySql => $"LIMIT {query.Take?.ToString(CultureInfo.InvariantCulture) ?? "18446744073709551615"}" + (query.Skip > 0 ? $" OFFSET {query.Skip}" : ""),
            QueryDialect.Sqlite => $"LIMIT {query.Take ?? -1}" + (query.Skip > 0 ? $" OFFSET {query.Skip}" : ""),
            // Snowflake's OFFSET belongs to LIMIT; LIMIT NULL means "no limit".
            QueryDialect.Snowflake => $"LIMIT {query.Take?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}" + (query.Skip > 0 ? $" OFFSET {query.Skip}" : ""),
            _ => string.Join(" ", new[] { query.Take is { } take ? $"LIMIT {take}" : null, query.Skip > 0 ? $"OFFSET {query.Skip}" : null }.Where(s => s is not null))
        };
    }

    /// <summary>The <c>FROM</c> clause's lines, as the command has them (with parameters) and as they're shown (with values).</summary>
    private sealed record SqlFrom(IReadOnlyList<string> Command, IReadOnlyList<string> Display)
    {
        /// <summary>The command's lines for a command (one line), the shown ones for the display text.</summary>
        public IReadOnlyList<string> For(string separator) => separator == "\n" ? Display : Command;
    }

    /// <summary>
    /// The <c>FROM</c> clause: the main source's table, then each join's. With joins, every table
    /// is aliased by its name in the query (the main source's, or the join's), so a source can be
    /// joined more than once. A join's own condition (<see cref="QueryJoin.Where"/>) is in its
    /// <c>ON</c>, its values among the query's <paramref name="parameters"/>.
    /// </summary>
    private static SqlFrom From(QueryDialect dialect, ResolvedQuery query, List<QueryParameter> parameters)
    {
        if (query.Joins.Count == 0)
            return new([$"FROM {Table(dialect, query.Source)}"], [$"FROM {Table(dialect, query.Source)}"]);
        var main = $"FROM {Table(dialect, query.Source)} AS {Quote(dialect, query.Source.Name)}";
        List<string> command = [main], display = [main];
        foreach (var j in query.Joins)
        {
            var w = new SqlWriter(dialect, query, parameters);
            w.Append($"{(j.Kind == JoinKind.Left ? "LEFT JOIN" : "INNER JOIN")} {Table(dialect, j.Source)} AS {Quote(dialect, j.Name)} ON "
                + string.Join(" AND ", j.On.Select(pair => $"{CompareExpression(dialect, query, pair.From)} = {CompareExpression(dialect, query, pair.To)}")));
            if (j.Where is { } condition)
            {
                w.Append(" AND (");
                WriteGroup(w, condition, top: true);
                w.Append(")");
            }
            command.Add(w.Command);
            display.Add(w.Display);
        }
        return new(command, display);
    }

    private static string Table(QueryDialect dialect, QuerySource source)
        => string.IsNullOrEmpty(source.Schema)
            ? Quote(dialect, source.StoredName)
            : $"{Quote(dialect, source.Schema)}.{Quote(dialect, source.StoredName)}";

    /// <summary>A field's column: qualified by its table's alias when the query joins.</summary>
    private static string ColumnOf(QueryDialect dialect, ResolvedQuery query, QueryField field)
        => query.Joins.Count == 0
            ? Quote(dialect, field.StoredName)
            : $"{Quote(dialect, query.TableOf(field))}.{Quote(dialect, field.StoredName)}";

    private static string Column(QueryDialect dialect, ResolvedQuery query, QueryField field)
    {
        var column = ColumnOf(dialect, query, field);
        return field.StoredName == field.Name ? column : $"{column} AS {Quote(dialect, field.Name)}";
    }

    private static string CompareExpression(QueryDialect dialect, ResolvedQuery query, QueryField field)
        => dialect == QueryDialect.Sqlite && field.Type == QueryFieldType.Decimal
            ? $"CAST({ColumnOf(dialect, query, field)} AS REAL)"
            : ColumnOf(dialect, query, field);

    internal static string Quote(QueryDialect dialect, string identifier) => dialect switch
    {
        QueryDialect.SqlServer => "[" + identifier.Replace("]", "]]") + "]",
        QueryDialect.MySql => "`" + identifier.Replace("`", "``") + "`",
        _ => "\"" + identifier.Replace("\"", "\"\"") + "\""
    };

    /// <summary>The value as the provider stores it, for a parameter.</summary>
    internal static object Stored(QueryDialect dialect, QueryField field, object value) => (dialect, value) switch
    {
        (QueryDialect.PostgreSql, QueryKey key) => key.Hex,
        (_, QueryKey key) => key.Bytes,
        (QueryDialect.PostgreSql, DateTime dt) => dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        (QueryDialect.Sqlite, decimal m) => (double)m,
        (QueryDialect.Sqlite, bool b) => b ? 1L : 0L,
        (QueryDialect.Sqlite, DateTime dt) => dt.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        (QueryDialect.Sqlite, DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        (QueryDialect.Sqlite, TimeOnly t) => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        (QueryDialect.Sqlite, Guid g) => g.ToString().ToUpperInvariant(),
        (QueryDialect.SqlServer or QueryDialect.MySql, DateOnly d) => d.ToDateTime(TimeOnly.MinValue),
        (QueryDialect.SqlServer or QueryDialect.MySql, TimeOnly t) => t.ToTimeSpan(),
        _ => value
    };

    /// <summary>The value written as a literal in the dialect.</summary>
    internal static string Literal(QueryDialect dialect, object? stored) => stored switch
    {
        null => "NULL",
        string s => "'" + (dialect == QueryDialect.MySql ? s.Replace("\\", "\\\\") : s).Replace("'", "''") + "'",
        bool b => dialect is QueryDialect.SqlServer ? (b ? "1" : "0") : (b ? "TRUE" : "FALSE"),
        byte[] bytes => dialect switch
        {
            QueryDialect.SqlServer => "0x" + Convert.ToHexString(bytes),
            QueryDialect.Snowflake => "TO_BINARY('" + Convert.ToHexString(bytes) + "', 'HEX')",
            QueryDialect.DuckDb => "from_hex('" + Convert.ToHexString(bytes) + "')",
            _ => "X'" + Convert.ToHexString(bytes) + "'"
        },
        DateTime dt => "'" + dt.ToString(dt.Kind == DateTimeKind.Utc ? "yyyy-MM-dd HH:mm:ss.FFFFFFFZ" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "'",
        DateOnly d => "'" + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "'",
        TimeOnly t => "'" + t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "'",
        TimeSpan ts => "'" + ts.ToString("c", CultureInfo.InvariantCulture) + "'",
        Guid g => dialect == QueryDialect.DuckDb ? "'" + g + "'::UUID" : "'" + g + "'",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => "'" + stored.ToString()?.Replace("'", "''") + "'"
    };

    /// <summary>Writes the command and the display text side by side.</summary>
    private sealed class SqlWriter(QueryDialect dialect, ResolvedQuery query, List<QueryParameter> parameters)
    {
        private readonly StringBuilder _command = new();
        private readonly StringBuilder _display = new();
        private readonly List<QueryParameter> _parameters = parameters;

        public QueryDialect Dialect => dialect;
        public ResolvedQuery Query => query;
        public string Command => _command.ToString();
        public string Display => _display.ToString();
        public IReadOnlyList<QueryParameter> Parameters => _parameters;

        public SqlWriter Append(string text)
        {
            _command.Append(text);
            _display.Append(text);
            return this;
        }

        public SqlWriter Value(QueryField field, object value)
        {
            var stored = Stored(dialect, field, value);
            var name = "p" + _parameters.Count;
            _parameters.Add(new QueryParameter(name, stored));
            // Snowflake binds :name; DuckDB.NET binds $name; the other SQL providers bind @name.
            var prefix = dialect switch
            {
                QueryDialect.Snowflake => ':',
                QueryDialect.DuckDb => '$',
                _ => '@'
            };
            _command.Append(prefix).Append(name);
            _display.Append(Literal(dialect, stored));
            return this;
        }
    }
}
