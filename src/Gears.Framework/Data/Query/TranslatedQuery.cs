namespace Gears.Data.Query;

/// <summary>A query in a database's own language.</summary>
public sealed class TranslatedQuery
{
    /// <summary>Where it runs.</summary>
    public required QueryDialect Dialect { get; init; }

    /// <summary>
    /// The query as a person reads and writes it, with the values written in: SQL, a MongoDB
    /// <c>find</c> command (JSON) or a LiteDB query. Runnable as a raw query.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>The language of <see cref="Text"/>, as editors name it: <c>sql</c> or <c>json</c>.</summary>
    public string Language => Dialect == QueryDialect.MongoDb ? "json" : "sql";

    /// <summary>The fields each result row holds, in order.</summary>
    public required IReadOnlyList<QueryField> Columns { get; init; }

    /// <summary>What the translation couldn't express, such as a sort LiteDB can't do.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>The parameterized commands for SQL dialects and LiteDB; <see langword="null"/> for MongoDB.</summary>
    public CommandSpec? Command { get; init; }

    /// <summary>The <c>find</c> parts for MongoDB; <see langword="null"/> otherwise, and for summarizing queries.</summary>
    public MongoFindSpec? Mongo { get; init; }

    /// <summary>The <c>aggregate</c> parts for a summarizing MongoDB query; <see langword="null"/> otherwise.</summary>
    public MongoAggregateSpec? MongoAggregate { get; init; }

    /// <summary>
    /// What a summarizing query groups and totals, for databases that can't do it themselves
    /// (LiteDB): the runner reads the matching records (<see cref="CommandSpec.Select"/>) and
    /// summarizes them with <see cref="QuerySummarizer"/>. <see langword="null"/> otherwise.
    /// </summary>
    public QuerySummary? Summary { get; init; }

    /// <summary>
    /// A joined query on a database that can't join (LiteDB), or any query on
    /// <see cref="QueryDialect.Memory"/>: the collections to read, and the
    /// query to run over their records with <see cref="MemoryQuery.Run(QueryModel, IReadOnlyCollection{QuerySource}, Func{string, IEnumerable{Func{string, object}}})"/>.
    /// <see langword="null"/> otherwise.
    /// </summary>
    public JoinedReads? Joined { get; init; }
}

/// <summary>What a runner reads to join in memory, and the query it runs over the records.</summary>
/// <param name="Query">The query, joins included.</param>
/// <param name="Sources">Its sources, as <see cref="MemoryQuery"/> takes them.</param>
/// <param name="Reads">Each source to read once: its name and its collection.</param>
public sealed record JoinedReads(QueryModel Query, IReadOnlyList<QuerySource> Sources, IReadOnlyList<JoinedRead> Reads);

/// <summary>A collection a joined query reads whole.</summary>
/// <param name="Source">The source's <see cref="QuerySource.Name"/>.</param>
/// <param name="Collection">Its collection.</param>
public sealed record JoinedRead(string Source, string Collection);

/// <summary>A parameter of a <see cref="CommandSpec"/>.</summary>
/// <param name="Name">The name, without its prefix (the command writes <c>@Name</c>).</param>
/// <param name="Value">The value, already in the form the provider stores (see each dialect).</param>
public sealed record QueryParameter(string Name, object? Value);

/// <summary>Parameterized commands: the rows, and their total without paging.</summary>
/// <param name="Select">Returns the rows.</param>
/// <param name="Count">Returns the number of matching rows, ignoring paging.</param>
/// <param name="Parameters">The parameters both use.</param>
/// <param name="Where">LiteDB only: the filter expression alone, for its query API; <see langword="null"/> without a filter.</param>
/// <param name="OrderBy">LiteDB only: the sort expression alone.</param>
public sealed record CommandSpec(string Select, string Count, IReadOnlyList<QueryParameter> Parameters, string? Where = null, string? OrderBy = null);

/// <summary>A MongoDB find, in Extended JSON (parse each part with <c>BsonDocument.Parse</c>).</summary>
/// <param name="Collection">The collection.</param>
/// <param name="Filter">The filter document.</param>
/// <param name="Projection">The projection, or <see langword="null"/> for whole documents.</param>
/// <param name="Sort">The sort document, or <see langword="null"/>.</param>
/// <param name="Skip">Documents to skip.</param>
/// <param name="Limit">The most to return, or <see langword="null"/>.</param>
public sealed record MongoFindSpec(string Collection, string Filter, string? Projection, string? Sort, int Skip, int? Limit);

/// <summary>A MongoDB aggregate for a summarizing query, in Extended JSON.</summary>
/// <param name="Collection">The collection.</param>
/// <param name="Pipeline">The stages that match and group (an array), without sorting or paging.</param>
/// <param name="Sort">The <c>$sort</c> document, or <see langword="null"/>.</param>
/// <param name="Skip">Groups to skip.</param>
/// <param name="Limit">The most groups to return, or <see langword="null"/>.</param>
public sealed record MongoAggregateSpec(string Collection, string Pipeline, string? Sort, int Skip, int? Limit);

/// <summary>Translates <see cref="QueryModel"/>s.</summary>
public static class QueryTranslator
{
    /// <summary>Translates <paramref name="query"/> on <paramref name="source"/> for <paramref name="dialect"/>.</summary>
    /// <exception cref="QueryException">The query doesn't fit the source.</exception>
    public static TranslatedQuery Translate(QueryModel query, QuerySource source, QueryDialect dialect)
        => Translate(query, [source], dialect);

    /// <summary>
    /// Translates <paramref name="query"/> for <paramref name="dialect"/>, given its main source
    /// and every source it joins (by <see cref="QuerySource.Name"/>).
    /// </summary>
    /// <exception cref="QueryException">The query doesn't fit the sources.</exception>
    public static TranslatedQuery Translate(QueryModel query, IReadOnlyCollection<QuerySource> sources, QueryDialect dialect)
    {
        var resolved = ResolvedQuery.Resolve(query, sources);
        return dialect switch
        {
            QueryDialect.Cosmos when resolved.Joins.Count > 0 => CosmosTranslator.Joined(resolved, query, sources),
            QueryDialect.Cosmos => CosmosTranslator.Translate(resolved),
            QueryDialect.MongoDb => MongoTranslator.Translate(resolved),
            QueryDialect.LiteDb when resolved.Joins.Count > 0 => LiteDbTranslator.Joined(resolved, query, sources),
            QueryDialect.LiteDb => LiteDbTranslator.Translate(resolved),
            QueryDialect.Memory => Memory(resolved, query, sources),
            _ => SqlTranslator.Translate(resolved, dialect)
        };
    }

    /// <summary>
    /// A query on tables that are read whole: the text is the SQL it amounts to, to read rather
    /// than to run, and <see cref="TranslatedQuery.Joined"/> is what to read and run over it.
    /// </summary>
    private static TranslatedQuery Memory(ResolvedQuery resolved, QueryModel query, IReadOnlyCollection<QuerySource> sources)
        => new()
        {
            Dialect = QueryDialect.Memory,
            Text = SqlTranslator.Translate(resolved, QueryDialect.DuckDb).Text,
            Columns = resolved.Columns,
            Joined = new JoinedReads(query, [.. sources],
                [.. new[] { resolved.Source }.Concat(resolved.Joins.Select(j => j.Source)).DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(s => new JoinedRead(s.Name, s.StoredName))])
        };
}
