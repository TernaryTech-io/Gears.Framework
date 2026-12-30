using System.Text.Json.Serialization;

namespace Gears.Data.Query;

/// <summary>A query against one source (a table or collection), independent of the database.</summary>
/// <remarks>
/// Field names are the schema's (<see cref="QueryField.Name"/>), not the stored names, so a query
/// survives renames that pin the stored name. Serializes as JSON for clients such as the Gears
/// Studio's filter builder.
/// </remarks>
public sealed class QueryModel
{
    /// <summary>The source's <see cref="QuerySource.Name"/>.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// Other sources joined to the rows, in order. Their fields are named <c>{Join}.{Field}</c>
    /// (<c>Customer.Name</c>) everywhere a field is named: columns, filters, groups, totals and
    /// sorts. A name without a dot is the main source's.
    /// </summary>
    public List<QueryJoin> Joins { get; set; } = [];

    /// <summary>
    /// The fields to return, in order. Empty returns every field: the main source's, then each
    /// join's. Ignored when the query summarizes.
    /// </summary>
    public List<string> Columns { get; set; } = [];

    /// <summary>
    /// The fields to group the rows by. A query with groups or <see cref="Aggregates"/> summarizes:
    /// it returns one row per group (one row in all, without groups), holding the groups' values
    /// and then the aggregates, and <see cref="Sort"/> names those columns.
    /// </summary>
    public List<QueryGroup> GroupBy { get; set; } = [];

    /// <summary>The totals each row of a summarizing query holds, worked out by the database.</summary>
    public List<QueryAggregate> Aggregates { get; set; } = [];

    /// <summary>Which rows to return; <see langword="null"/> or an empty group returns all.</summary>
    public FilterGroup? Filter { get; set; }

    /// <summary>The order, most significant first: fields, or a summarizing query's columns.</summary>
    public List<QuerySort> Sort { get; set; } = [];

    /// <summary>Rows to skip.</summary>
    public int Skip { get; set; }

    /// <summary>The most rows to return; <see langword="null"/> for no limit.</summary>
    public int? Take { get; set; }
}

/// <summary>Another source joined to a query's rows, matching fields that are equal.</summary>
public sealed class QueryJoin
{
    /// <summary>
    /// What its fields are called by (<c>Customer</c> in <c>Customer.Name</c>), unique in the
    /// query and not the main source's name. No dots, no leading <c>$</c>, at most 60 characters.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The joined source's <see cref="QuerySource.Name"/>. A source can be joined more than once, under other names.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>What it's joined to: empty for the main source, or an earlier join's <see cref="Name"/>.</summary>
    public string? From { get; set; }

    /// <summary>Whether rows without a match are kept.</summary>
    public JoinKind Kind { get; set; } = JoinKind.Inner;

    /// <summary>
    /// For a join along a relationship: the relationship, for the caller to work out
    /// <see cref="On"/> from (Gears, by the relationship's name, so the join follows renames). The
    /// translators only read <see cref="On"/>.
    /// </summary>
    public string? Relation { get; set; }

    /// <summary>The fields that must be equal; at least one pair. Each pair's types must fit (see <see cref="QueryValues.CanMatch"/>).</summary>
    public List<JoinMatch> On { get; set; } = [];

    /// <summary>
    /// A condition on the joined source's rows, beside <see cref="On"/>: only rows that match it
    /// are joined (SQL's <c>ON … AND …</c>). It names only this join's own fields, by their name in
    /// the source (<c>FileType</c>) or in the query (<c>Files.FileType</c>). With a left join, a row
    /// whose only matches fail it is kept without them, rather than left out as a filter would.
    /// <see langword="null"/> or an empty group joins every match. Not written when null, so saved queries without one read as before.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FilterGroup? Where { get; set; }
}

/// <summary>A pair of fields a join matches.</summary>
/// <param name="From">The field of what the join is joined to (<see cref="QueryJoin.From"/>), without its join's name: <c>CustomerId</c>.</param>
/// <param name="To">The joined source's field: <c>Id</c>.</param>
public sealed record JoinMatch(string From, string To);

/// <summary>Which rows a join keeps.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<JoinKind>))]
public enum JoinKind
{
    /// <summary>Only rows with a match ("Only matching rows").</summary>
    Inner,
    /// <summary>Every row, the joined fields empty where nothing matches ("Keep rows without a match").</summary>
    Left
}

/// <summary>A field to group by.</summary>
/// <param name="Field">The field's <see cref="QueryField.Name"/>; it's also the result column's name.</param>
/// <param name="Bucket">For dates: group by year, month or day (the column is then text, such as <c>2026-11</c>).</param>
public sealed record QueryGroup(string Field, DateBucket? Bucket = null);

/// <summary>What part of a date a group keeps.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DateBucket>))]
public enum DateBucket
{
    /// <summary>The year: <c>2026</c>.</summary>
    Year,
    /// <summary>The month: <c>2026-11</c>.</summary>
    Month,
    /// <summary>The day: <c>2026-11-01</c>.</summary>
    Day
}

/// <summary>A total over each group's rows.</summary>
/// <param name="Function">What to work out.</param>
/// <param name="Field">The field it's over; <see langword="null"/> for <see cref="AggregateFunction.Count"/> of the rows.</param>
/// <param name="Name">The result column's name; by default, such as <c>Count</c> or <c>Sum of Total</c>.</param>
public sealed record QueryAggregate(AggregateFunction Function, string? Field = null, string? Name = null);

/// <summary>An aggregate function.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AggregateFunction>))]
public enum AggregateFunction
{
    /// <summary>The rows; with a field, the rows where it has a value.</summary>
    Count,
    /// <summary>The sum of a number.</summary>
    Sum,
    /// <summary>The average of a number.</summary>
    Average,
    /// <summary>The smallest number, date, time or text.</summary>
    Minimum,
    /// <summary>The largest number, date, time or text.</summary>
    Maximum
}

/// <summary>One sort key.</summary>
/// <param name="Field">The field's <see cref="QueryField.Name"/>, or a summarizing query's column.</param>
/// <param name="Descending">Largest first.</param>
public sealed record QuerySort(string Field, bool Descending = false);

/// <summary>A filter: a <see cref="FilterGroup"/> or a <see cref="FilterCondition"/>.</summary>
/// <remarks>JSON carries the kind first: <c>{"kind": "group", …}</c> or <c>{"kind": "condition", …}</c>.</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FilterGroup), "group")]
[JsonDerivedType(typeof(FilterCondition), "condition")]
public abstract class FilterNode
{
}

/// <summary>How a group combines its children.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FilterLogic>))]
public enum FilterLogic
{
    /// <summary>Every child matches.</summary>
    And,
    /// <summary>Any child matches.</summary>
    Or
}

/// <summary>Conditions and groups combined with <see cref="Logic"/>. Groups nest.</summary>
public sealed class FilterGroup : FilterNode
{
    /// <summary>How the children combine.</summary>
    public FilterLogic Logic { get; set; } = FilterLogic.And;

    /// <summary>The conditions and nested groups. An empty group matches everything.</summary>
    public List<FilterNode> Children { get; set; } = [];
}

/// <summary>Compares one field.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FilterOperator>))]
public enum FilterOperator
{
    /// <summary>Equal to the value.</summary>
    Equals,
    /// <summary>Not equal to the value (rows without a value don't match).</summary>
    NotEquals,
    /// <summary>Text containing the value, ignoring case.</summary>
    Contains,
    /// <summary>Text not containing the value, ignoring case.</summary>
    NotContains,
    /// <summary>Text starting with the value, ignoring case.</summary>
    StartsWith,
    /// <summary>Text ending with the value, ignoring case.</summary>
    EndsWith,
    /// <summary>Greater than the value.</summary>
    GreaterThan,
    /// <summary>Greater than or equal to the value.</summary>
    GreaterThanOrEqual,
    /// <summary>Less than the value.</summary>
    LessThan,
    /// <summary>Less than or equal to the value.</summary>
    LessThanOrEqual,
    /// <summary>Between the two <see cref="FilterCondition.Values"/>, inclusive.</summary>
    Between,
    /// <summary>Equal to one of the <see cref="FilterCondition.Values"/>.</summary>
    In,
    /// <summary>Equal to none of the <see cref="FilterCondition.Values"/>.</summary>
    NotIn,
    /// <summary>No value (and, for text, the empty string).</summary>
    IsEmpty,
    /// <summary>Has a value (and, for text, not the empty string).</summary>
    IsNotEmpty
}

/// <summary>One condition on a field.</summary>
public sealed class FilterCondition : FilterNode
{
    /// <summary>The field's <see cref="QueryField.Name"/>.</summary>
    public string Field { get; set; } = string.Empty;

    /// <summary>The comparison.</summary>
    public FilterOperator Operator { get; set; }

    /// <summary>The value, as text in invariant form (see <see cref="QueryValues"/>), for single-value operators.</summary>
    public string? Value { get; set; }

    /// <summary>The values for <see cref="FilterOperator.Between"/> (two), <see cref="FilterOperator.In"/> and <see cref="FilterOperator.NotIn"/>.</summary>
    public List<string>? Values { get; set; }
}

/// <summary>What a field holds, which decides its operators and how values are written.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<QueryFieldType>))]
public enum QueryFieldType
{
    /// <summary>A Gears.Data <c>Key</c>: 12 bytes, written as 24 hex digits.</summary>
    Key,
    /// <summary>Text.</summary>
    Text,
    /// <summary>A whole number.</summary>
    Integer,
    /// <summary>An exact decimal number.</summary>
    Decimal,
    /// <summary>A floating-point number.</summary>
    Double,
    /// <summary>True or false.</summary>
    Boolean,
    /// <summary>A date and time.</summary>
    DateTime,
    /// <summary>A date.</summary>
    Date,
    /// <summary>A time of day.</summary>
    Time,
    /// <summary>A GUID.</summary>
    Guid
}

/// <summary>A field of a <see cref="QuerySource"/>.</summary>
/// <param name="Name">The name queries use.</param>
/// <param name="StoredName">The column or document field in the database.</param>
/// <param name="Type">What it holds.</param>
/// <param name="Nullable">Whether it can be empty.</param>
public sealed record QueryField(string Name, string StoredName, QueryFieldType Type, bool Nullable = true);

/// <summary>A table or collection that can be queried, and its fields.</summary>
/// <param name="Name">The name queries use.</param>
/// <param name="StoredName">The table or collection in the database.</param>
/// <param name="Fields">Its fields.</param>
/// <param name="Schema">
/// The table's schema in a SQL database (<c>dbo</c>, <c>crm</c>); <see langword="null"/> for the
/// connection's default. Document databases have none.
/// </param>
public sealed record QuerySource(string Name, string StoredName, IReadOnlyList<QueryField> Fields, string? Schema = null)
{
    /// <summary>The field named <paramref name="name"/> (ignoring case), or <see langword="null"/>.</summary>
    public QueryField? Field(string name)
        => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Where a translation runs.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<QueryDialect>))]
public enum QueryDialect
{
    /// <summary>PostgreSQL.</summary>
    PostgreSql,
    /// <summary>Microsoft SQL Server.</summary>
    SqlServer,
    /// <summary>MySQL.</summary>
    MySql,
    /// <summary>SQLite, as Entity Framework Core stores values (decimals and dates as text).</summary>
    Sqlite,
    /// <summary>MongoDB: a <c>find</c> command.</summary>
    MongoDb,
    /// <summary>LiteDB: its SQL-like query language.</summary>
    LiteDb,
    /// <summary>Snowflake SQL. Parameters are <c>:p0</c>…, as the Snowflake connector binds them.</summary>
    Snowflake,
    /// <summary>Azure Cosmos DB for NoSQL.</summary>
    Cosmos,
    /// <summary>DuckDB SQL.</summary>
    DuckDb,
    /// <summary>
    /// No database at all: a store that only hands over whole tables (a spreadsheet behind an API).
    /// Each is read, and the query runs over its rows in memory (<see cref="TranslatedQuery.Joined"/>).
    /// </summary>
    Memory
}
