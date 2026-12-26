using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gears.Data.Query;

/// <summary>
/// Writes a query as a MongoDB <c>find</c> command in Extended JSON, which both the shell's
/// <c>db.runCommand(…)</c> and the driver's <c>BsonDocument.Parse</c> read.
/// </summary>
/// <remarks>
/// Values follow how Gears.Data and the EF Core provider store them: keys as ObjectIds, decimals
/// as Decimal128, dates as UTC dates, GUIDs as standard UUIDs (binary subtype 4). Text matching
/// ignores case through anchored, escaped regular expressions. A summarizing query is an
/// <c>aggregate</c> command: <c>$match</c>, <c>$group</c>, then <c>$project</c> to the result's columns.
/// A joined query is an <c>aggregate</c> too: a <c>$lookup</c> and an <c>$unwind</c> per join (see
/// <see cref="Joined"/>).
/// </remarks>
internal static class MongoTranslator
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static TranslatedQuery Translate(ResolvedQuery query)
    {
        if (query.Joins.Count > 0)
            return Joined(query);
        var filter = query.Filter is null ? new JsonObject() : Group(query.Filter, f => f.StoredName);
        if (query.Summarizes)
            return Summarize(query, filter);

        JsonObject? projection = null;
        if (query.Columns.Count != query.Source.Fields.Count)
        {
            projection = [];
            foreach (var column in query.Columns)
                projection[column.StoredName] = 1;
            // _id comes back unless it's excluded.
            if (!query.Columns.Any(c => c.StoredName == "_id"))
                projection["_id"] = 0;
        }

        JsonObject? sort = null;
        if (query.Sort.Count > 0)
        {
            sort = [];
            foreach (var (field, descending) in query.Sort)
                sort[field.StoredName] = descending ? -1 : 1;
        }

        var command = new JsonObject
        {
            ["find"] = query.Source.StoredName,
            ["filter"] = filter.DeepClone()
        };
        if (projection is not null)
            command["projection"] = projection.DeepClone();
        if (sort is not null)
            command["sort"] = sort.DeepClone();
        if (query.Skip > 0)
            command["skip"] = query.Skip;
        if (query.Take is { } take)
            command["limit"] = take;

        return new TranslatedQuery
        {
            Dialect = QueryDialect.MongoDb,
            Text = command.ToJsonString(Indented),
            Columns = query.Columns,
            Mongo = new MongoFindSpec(query.Source.StoredName, filter.ToJsonString(), projection?.ToJsonString(), sort?.ToJsonString(), query.Skip, query.Take)
        };
    }

    private static TranslatedQuery Summarize(ResolvedQuery query, JsonObject filter)
    {
        var id = new JsonObject();
        for (var i = 0; i < query.Groups.Count; i++)
        {
            var g = query.Groups[i];
            id[$"g{i}"] = g.Bucket is { } bucket
                ? new JsonObject
                {
                    ["$dateToString"] = new JsonObject
                    {
                        ["format"] = bucket switch { DateBucket.Year => "%Y", DateBucket.Month => "%Y-%m", _ => "%Y-%m-%d" },
                        ["date"] = "$" + g.Field.StoredName
                    }
                }
                : "$" + g.Field.StoredName;
        }
        var group = new JsonObject { ["_id"] = query.Groups.Count == 0 ? null : id };
        for (var i = 0; i < query.Aggregates.Count; i++)
            group[$"a{i}"] = Aggregate(query.Aggregates[i]);
        var project = new JsonObject { ["_id"] = 0 };
        for (var i = 0; i < query.Groups.Count; i++)
            project[query.Groups[i].Output.Name] = $"$_id.g{i}";
        for (var i = 0; i < query.Aggregates.Count; i++)
            project[query.Aggregates[i].Output.Name] = $"$a{i}";

        var pipeline = new JsonArray();
        if (filter.Count > 0)
            pipeline.Add(new JsonObject { ["$match"] = filter });
        pipeline.Add(new JsonObject { ["$group"] = group });
        pipeline.Add(new JsonObject { ["$project"] = project });

        JsonObject? sort = null;
        if (query.Sort.Count > 0)
        {
            sort = [];
            foreach (var (field, descending) in query.Sort)
                sort[field.Name] = descending ? -1 : 1;
        }
        var shown = (JsonArray)pipeline.DeepClone();
        if (sort is not null)
            shown.Add(new JsonObject { ["$sort"] = sort.DeepClone() });
        if (query.Skip > 0)
            shown.Add(new JsonObject { ["$skip"] = query.Skip });
        if (query.Take is { } take)
            shown.Add(new JsonObject { ["$limit"] = take });
        var command = new JsonObject { ["aggregate"] = query.Source.StoredName, ["pipeline"] = shown, ["cursor"] = new JsonObject() };

        return new TranslatedQuery
        {
            Dialect = QueryDialect.MongoDb,
            Text = command.ToJsonString(Indented),
            Columns = query.Columns,
            MongoAggregate = new MongoAggregateSpec(query.Source.StoredName, pipeline.ToJsonString(), sort?.ToJsonString(), query.Skip, query.Take)
        };
    }

    /// <summary>
    /// A joined query, as an <c>aggregate</c>:
    /// <list type="bullet">
    /// <item>The filter first when it names only the main source's fields, else after the joins.</item>
    /// <item>Per join, a <c>$lookup</c> into <c>__{Join}</c> matching its pairs (<c>$expr</c>, a value
    /// on the near side required, as SQL never matches an empty one), then an <c>$unwind</c>, keeping
    /// rows without a match for a left join. A joined field is at <c>__{Join}.{stored name}</c>.</item>
    /// <item>Then the groups and totals, or the columns; the result's columns are named <c>c0</c>,
    /// <c>c1</c>… (a column's name has a dot, which MongoDB reads as a path), and a sort by a field
    /// that isn't a column gets its own (<c>s0</c>…).</item>
    /// </list>
    /// </summary>
    private static TranslatedQuery Joined(ResolvedQuery query)
    {
        string PathOf(QueryField field) => query.TableOf(field) is var table && string.Equals(table, query.Source.Name, StringComparison.OrdinalIgnoreCase)
            ? field.StoredName : $"__{table}.{field.StoredName}";
        var pipeline = new JsonArray();
        var joinedFilter = query.Filter is { } f && Fields(f).Any(field => PathOf(field).StartsWith("__", StringComparison.Ordinal));
        if (query.Filter is not null && !joinedFilter)
            pipeline.Add(new JsonObject { ["$match"] = Group(query.Filter, PathOf) });
        foreach (var join in query.Joins)
        {
            var let = new JsonObject();
            var conditions = new JsonArray();
            for (var k = 0; k < join.On.Count; k++)
            {
                var (from, to) = join.On[k];
                let[$"v{k}"] = "$" + PathOf(from);
                // Missing and null sort below every value, so "greater than null" means "has a value".
                conditions.Add(new JsonObject { ["$gt"] = new JsonArray($"$$v{k}", null) });
                conditions.Add(new JsonObject { ["$eq"] = new JsonArray("$" + to.StoredName, $"$$v{k}") });
            }
            pipeline.Add(new JsonObject
            {
                ["$lookup"] = new JsonObject
                {
                    ["from"] = join.Source.StoredName,
                    ["let"] = let,
                    // Its own condition (QueryJoin.Where) on the joined documents, whose fields are at their root here.
                    ["pipeline"] = join.Where is { } own
                        ? new JsonArray(new JsonObject { ["$match"] = new JsonObject { ["$expr"] = new JsonObject { ["$and"] = conditions } } },
                            new JsonObject { ["$match"] = Group(own, field => field.StoredName) })
                        : new JsonArray(new JsonObject { ["$match"] = new JsonObject { ["$expr"] = new JsonObject { ["$and"] = conditions } } }),
                    ["as"] = "__" + join.Name
                }
            });
            pipeline.Add(new JsonObject
            {
                ["$unwind"] = new JsonObject { ["path"] = "$__" + join.Name, ["preserveNullAndEmptyArrays"] = join.Kind == JoinKind.Left }
            });
        }
        if (query.Filter is not null && joinedFilter)
            pipeline.Add(new JsonObject { ["$match"] = Group(query.Filter, PathOf) });

        var project = new JsonObject { ["_id"] = 0 };
        var sort = query.Sort.Count > 0 ? new JsonObject() : null;
        if (query.Summarizes)
        {
            var id = new JsonObject();
            for (var i = 0; i < query.Groups.Count; i++)
            {
                var g = query.Groups[i];
                id[$"g{i}"] = g.Bucket is { } bucket
                    ? new JsonObject
                    {
                        ["$dateToString"] = new JsonObject
                        {
                            ["format"] = bucket switch { DateBucket.Year => "%Y", DateBucket.Month => "%Y-%m", _ => "%Y-%m-%d" },
                            ["date"] = "$" + PathOf(g.Field)
                        }
                    }
                    : "$" + PathOf(g.Field);
            }
            var group = new JsonObject { ["_id"] = query.Groups.Count == 0 ? null : id };
            for (var i = 0; i < query.Aggregates.Count; i++)
                group[$"a{i}"] = Aggregate(query.Aggregates[i], PathOf);
            pipeline.Add(new JsonObject { ["$group"] = group });
            for (var i = 0; i < query.Groups.Count; i++)
                project[$"c{i}"] = $"$_id.g{i}";
            for (var i = 0; i < query.Aggregates.Count; i++)
                project[$"c{query.Groups.Count + i}"] = $"$a{i}";
            foreach (var (field, descending) in query.Sort)
                sort![$"c{query.Columns.ToList().IndexOf(field)}"] = descending ? -1 : 1;
        }
        else
        {
            for (var i = 0; i < query.Columns.Count; i++)
                project[$"c{i}"] = "$" + PathOf(query.Columns[i]);
            for (var k = 0; k < query.Sort.Count; k++)
            {
                var (field, descending) = query.Sort[k];
                var column = query.Columns.ToList().IndexOf(field);
                var name = column >= 0 ? $"c{column}" : $"s{k}";
                if (column < 0)
                    project[name] = "$" + PathOf(field);
                sort![name] = descending ? -1 : 1;
            }
        }
        pipeline.Add(new JsonObject { ["$project"] = project });

        var shown = (JsonArray)pipeline.DeepClone();
        if (sort is not null)
            shown.Add(new JsonObject { ["$sort"] = sort.DeepClone() });
        if (query.Skip > 0)
            shown.Add(new JsonObject { ["$skip"] = query.Skip });
        if (query.Take is { } take)
            shown.Add(new JsonObject { ["$limit"] = take });
        var command = new JsonObject { ["aggregate"] = query.Source.StoredName, ["pipeline"] = shown, ["cursor"] = new JsonObject() };

        return new TranslatedQuery
        {
            Dialect = QueryDialect.MongoDb,
            Text = command.ToJsonString(Indented),
            // Read from the result by their aliases.
            Columns = [.. query.Columns.Select((c, i) => c with { StoredName = $"c{i}" })],
            MongoAggregate = new MongoAggregateSpec(query.Source.StoredName, pipeline.ToJsonString(), sort?.ToJsonString(), query.Skip, query.Take)
        };
    }

    /// <summary>The fields a filter's conditions name.</summary>
    private static IEnumerable<QueryField> Fields(ResolvedGroup group)
        => group.Children.SelectMany(child => child switch
        {
            ResolvedGroup nested => Fields(nested),
            ResolvedCondition condition => [condition.Field],
            _ => []
        });

    private static JsonObject Aggregate(ResolvedAggregate aggregate) => Aggregate(aggregate, f => f.StoredName);

    private static JsonObject Aggregate(ResolvedAggregate aggregate, Func<QueryField, string> path)
    {
        var value = aggregate.Field is { } field ? "$" + path(field) : null;
        return aggregate.Function switch
        {
            AggregateFunction.Count when value is null => new JsonObject { ["$sum"] = 1 },
            // Missing and null sort below every value, so "greater than null" means "has a value".
            AggregateFunction.Count => new JsonObject { ["$sum"] = new JsonObject { ["$cond"] = new JsonArray(new JsonObject { ["$gt"] = new JsonArray(value, null) }, 1, 0) } },
            AggregateFunction.Sum => new JsonObject { ["$sum"] = value },
            AggregateFunction.Average => new JsonObject { ["$avg"] = value },
            AggregateFunction.Minimum => new JsonObject { ["$min"] = value },
            _ => new JsonObject { ["$max"] = value }
        };
    }

    private static JsonObject Group(ResolvedGroup group, Func<QueryField, string> path)
    {
        var parts = group.Children.Select(child => child switch
        {
            ResolvedGroup nested => Group(nested, path),
            ResolvedCondition condition => Condition(condition, path),
            _ => throw new InvalidOperationException()
        }).ToList();
        if (parts.Count == 1)
            return parts[0];
        return new JsonObject { [group.Logic == FilterLogic.And ? "$and" : "$or"] = new JsonArray([.. parts]) };
    }

    private static JsonObject Condition(ResolvedCondition c, Func<QueryField, string> path)
    {
        var name = path(c.Field);
        JsonNode Value(int i) => ToJson(c.Values[i]);
        JsonArray All() => new([.. c.Values.Select(ToJson)]);
        JsonObject Like(string pattern) => new() { ["$regex"] = pattern, ["$options"] = "i" };
        string Escaped() => System.Text.RegularExpressions.Regex.Escape((string)c.Values[0]);

        JsonNode? match = c.Operator switch
        {
            FilterOperator.Equals => Value(0),
            FilterOperator.NotEquals => new JsonObject { ["$ne"] = Value(0) },
            FilterOperator.GreaterThan => new JsonObject { ["$gt"] = Value(0) },
            FilterOperator.GreaterThanOrEqual => new JsonObject { ["$gte"] = Value(0) },
            FilterOperator.LessThan => new JsonObject { ["$lt"] = Value(0) },
            FilterOperator.LessThanOrEqual => new JsonObject { ["$lte"] = Value(0) },
            FilterOperator.Between => new JsonObject { ["$gte"] = Value(0), ["$lte"] = Value(1) },
            FilterOperator.In => new JsonObject { ["$in"] = All() },
            FilterOperator.NotIn => new JsonObject { ["$nin"] = All() },
            FilterOperator.Contains => Like(Escaped()),
            FilterOperator.NotContains => new JsonObject { ["$not"] = Like(Escaped()) },
            FilterOperator.StartsWith => Like("^" + Escaped()),
            FilterOperator.EndsWith => Like(Escaped() + "$"),
            // A null match also matches a missing field.
            FilterOperator.IsEmpty => c.Field.Type == QueryFieldType.Text ? new JsonObject { ["$in"] = new JsonArray(null, "") } : null,
            FilterOperator.IsNotEmpty => c.Field.Type == QueryFieldType.Text ? new JsonObject { ["$nin"] = new JsonArray(null, "") } : new JsonObject { ["$ne"] = null },
            _ => throw new InvalidOperationException()
        };
        return new JsonObject { [name] = match };
    }

    /// <summary>A value in (relaxed) Extended JSON.</summary>
    internal static JsonNode ToJson(object value) => value switch
    {
        string s => JsonValue.Create(s)!,
        long l => JsonValue.Create(l),
        double d => JsonValue.Create(d),
        bool b => JsonValue.Create(b),
        decimal m => new JsonObject { ["$numberDecimal"] = m.ToString(CultureInfo.InvariantCulture) },
        DateTime dt => new JsonObject { ["$date"] = Utc(dt).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) },
        DateOnly d => new JsonObject { ["$date"] = d.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture) },
        TimeOnly t => JsonValue.Create(t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture))!,
        Guid g => new JsonObject { ["$binary"] = new JsonObject { ["base64"] = Convert.ToBase64String(g.ToByteArray(bigEndian: true)), ["subType"] = "04" } },
        QueryKey key => new JsonObject { ["$oid"] = key.Hex },
        _ => JsonValue.Create(value.ToString())!
    };

    private static DateTime Utc(DateTime dt) => dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
}
