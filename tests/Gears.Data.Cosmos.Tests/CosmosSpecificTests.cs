using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using Gears.Data.Query;

namespace Gears.Data.Cosmos.Tests;

public sealed class CosmosSpecificTests
{
    [Fact]
    public void Model_uses_id_partition_and_etag_without_unique_indexes()
    {
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        using var db = host.OpenCosmos();
        var entity = db.Model.FindEntityType(typeof(Note))!;

        Assert.Equal("notes", entity.GetContainer());
        Assert.Equal([nameof(IRecord.Id)], entity.GetPartitionKeyPropertyNames());
        Assert.Equal("id", CosmosPropertyExtensions.GetJsonPropertyName(entity.FindProperty(nameof(IRecord.Id))!));
        var stamp = entity.FindProperty(nameof(IRecord.TimeStamp))!;
        Assert.Equal("_etag", CosmosPropertyExtensions.GetJsonPropertyName(stamp));
        Assert.True(stamp.IsConcurrencyToken);
        Assert.Empty(entity.GetIndexes());
    }

    [Fact]
    public async Task Primitive_collections_are_stored_as_json_arrays()
    {
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        var person = host.Provider.Insert(new Person
        {
            Name = "Rae",
            Tags = ["vip", "early-adopter"]
        });

        using var client = host.Client();
        var stored = await client.GetContainer(host.DatabaseName, "people")
            .ReadItemAsync<JObject>(
                person.Id.ToString(),
                new PartitionKey(person.Id.ToString()),
                cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["vip", "early-adopter"], stored.Resource["Tags"]!.Values<string>());
        Assert.Equal(["vip", "early-adopter"], host.Provider.Fetch<Person>(person.Id).Tags);
    }

    [Fact]
    public async Task ETag_rejects_a_stale_write()
    {
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        var note = host.Provider.Insert(new Note { Sequence = 1, Text = "before" });

        using var left = host.OpenCosmos();
        using var right = host.OpenCosmos();
        var a = left.Fetch<Note>(note.Id);
        var b = right.Fetch<Note>(note.Id);
        a.Text = "left";
        b.Text = "right";
        await left.SaveChangesAsync(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => right.SaveChangesAsync(TestContext.Current.CancellationToken));
        left.Entry(a).State = EntityState.Detached;
        right.Entry(b).State = EntityState.Detached;
    }

    [Fact]
    public async Task External_documents_require_the_id_partition()
    {
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        using var client = host.Client();
        var database = client.GetDatabase(host.DatabaseName);
        await database.CreateContainerIfNotExistsAsync(
            new ContainerProperties("external_documents", "/id"),
            cancellationToken: TestContext.Current.CancellationToken);
        await database.GetContainer("external_documents").CreateItemAsync(
            new
            {
                id = "NZ",
                Name = "New Zealand",
                legacy = "keep"
            },
            new PartitionKey("NZ"),
            cancellationToken: TestContext.Current.CancellationToken);

        var document = host.External.Fetch<CosmosExternalDocument>(Key.Of("NZ"));
        Assert.Equal("New Zealand", document.Name);
        document.Name = "Aotearoa New Zealand";
        host.External.Update(document);

        var response = await database.GetContainer("external_documents")
            .ReadItemAsync<JObject>(
                "NZ",
                new PartitionKey("NZ"),
                cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Aotearoa New Zealand", (string?)response.Resource["Name"]);
    }

    [Fact]
    public void External_documents_with_non_string_keys_are_refused()
    {
        using var host = new CosmosTestHost();
        host.Settings.AutoConfigure = false;
        var options = new DbContextOptionsBuilder();
        CosmosBuilderExtensions.ApplyDefaults(host.Settings, options);
        options.ConfigureWarnings(warnings =>
            warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        if (CosmosServer.HttpClient is { } httpClient)
            options.UseCosmos(
                host.Settings.ConnectionString,
                host.DatabaseName,
                cosmos => cosmos
                    .ConnectionMode(ConnectionMode.Gateway)
                    .HttpClientFactory(() => httpClient));
        var db = new InvalidCosmosDb(host.Settings, options.Options, NullLogger.Instance);

        var error = Assert.Throws<NotSupportedException>(db.ValidateExternalKey);
        Assert.Contains("exactly one string [Key]", error.Message);
    }

    [Fact]
    public async Task Translated_query_runs_against_the_container()
    {
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        host.Provider.Insert(
        [
            new Note { Sequence = 1, Text = "alpha" },
            new Note { Sequence = 2, Text = "beta" },
            new Note { Sequence = 3, Text = "gamma" }
        ]);

        var source = new QuerySource(
            "Note",
            "notes",
            [
                new QueryField("Id", "id", QueryFieldType.Key),
                new QueryField("Sequence", "Sequence", QueryFieldType.Integer),
                new QueryField("Text", "Text", QueryFieldType.Text)
            ]);
        var query = QueryTranslator.Translate(
            new QueryModel
            {
                Source = "Note",
                Columns = ["Sequence", "Text"],
                Filter = new FilterGroup
                {
                    Children =
                    [
                        new FilterCondition
                        {
                            Field = "Text",
                            Operator = FilterOperator.Contains,
                            Value = "mm"
                        }
                    ]
                }
            },
            source,
            QueryDialect.Cosmos);
        var definition = new QueryDefinition(query.Command!.Select);
        foreach (var parameter in query.Command.Parameters)
            definition.WithParameter("@" + parameter.Name, parameter.Value);

        using var client = host.Client();
        using var iterator = client.GetContainer(host.DatabaseName, "notes")
            .GetItemQueryIterator<JObject>(definition);
        var result = await iterator.ReadNextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Count);
        Assert.Equal(3, (int?)result.First()["Sequence"]);

        var summary = QueryTranslator.Translate(
            new QueryModel
            {
                Source = "Note",
                GroupBy = [new QueryGroup("Text")],
                Aggregates = [new QueryAggregate(AggregateFunction.Count, Name: "Notes")]
            },
            source,
            QueryDialect.Cosmos);
        using var summaryIterator = client.GetContainer(host.DatabaseName, "notes")
            .GetItemQueryIterator<JObject>(new QueryDefinition(summary.Command!.Select));
        Assert.Equal(3, (await summaryIterator.ReadNextAsync(TestContext.Current.CancellationToken)).Count);

        using var countIterator = client.GetContainer(host.DatabaseName, "notes")
            .GetItemQueryIterator<long>(new QueryDefinition(summary.Command.Count));
        Assert.Equal(3, (await countIterator.ReadNextAsync(TestContext.Current.CancellationToken)).Single());
    }

    [Fact]
    public void Create_script_describes_the_containers()
    {
        using var host = new CosmosTestHost();

        var script = host.Builder.GenerateCreateScript();

        Assert.Contains($"database {host.DatabaseName}", script);
        Assert.Contains("container notes (partition key /id): Note", script);
        Assert.Contains("_etag", script);
        Assert.False(host.StoreExists);
    }

    [Fact]
    public void Capabilities_describe_a_document_store_without_indexes()
    {
        Assert.False(DataSourceProvider.Cosmos.SupportsIndexes());
        Assert.False(DataSourceProvider.Cosmos.SupportsSchemas());
        Assert.False(DataSourceProvider.Cosmos.SupportsMigrations());
        Assert.False(DataSourceProvider.Cosmos.SupportsNavigations());
        Assert.False(DataSourceProvider.Cosmos.SupportsColumnFacets());
    }

    [Fact]
    public async Task Async_provider_calls_never_block()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = new CosmosTestHost(settings => settings.AdditionalProperties[CosmosTestHost.RefuseSyncIo] = "true");
        using (var client = host.Client())
        {
            // The builder is synchronous, so the store is made through the SDK instead.
            var database = (await client.CreateDatabaseIfNotExistsAsync(host.DatabaseName, cancellationToken: token)).Database;
            await database.CreateContainerIfNotExistsAsync("notes", "/id", cancellationToken: token);
        }
        var provider = host.Provider;

        var note = await provider.InsertAsync(new Note { Sequence = 1, Text = "one" }, token);
        await provider.InsertAsync([new Note { Sequence = 2, Text = "two" }, new Note { Sequence = 3, Text = "three" }], token);
        var fetched = await provider.FetchAsync<Note>(note.Id, token);
        fetched.Text = "updated";
        await provider.UpdateAsync(fetched, token);
        await provider.UpsertAsync(new Note { Sequence = 4, Text = "four" }, token);
        Assert.Equal("updated", (await provider.FetchAsync<Note>(note.Id, token)).Text);
        await provider.DeleteAsync<Note>(note.Id, token);
        await Assert.ThrowsAnyAsync<Exception>(() => provider.FetchAsync<Note>(note.Id, token));

        // The non-generic overloads are what Gears.Data.Api's DynamicController calls.
        var dynamic = (CosmosTestProvider)provider;
        IRecord record = new Note { Sequence = 5, Text = "five" };
        record = await dynamic.InsertAsync(record, token);
        var stored = (Note)await dynamic.FetchAsync(typeof(Note), record.Id, token);
        stored.Text = "five, updated";
        await dynamic.UpdateAsync((IRecord)stored, token);
        Assert.Equal("five, updated", ((Note)await dynamic.FetchAsync(typeof(Note), record.Id, token)).Text);
        await dynamic.DeleteAsync(typeof(Note), record.Id, token);
        await Assert.ThrowsAnyAsync<Exception>(() => dynamic.FetchAsync(typeof(Note), record.Id, token));
    }

    [Fact]
    public async Task Date_filters_match_how_dates_are_stored()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = new CosmosTestHost();
        host.Builder.CreateDatabase(false);
        var tenAm = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        host.Provider.Insert(
        [
            new Note { Sequence = 1, Text = "on the second", CreatedOn = tenAm },
            new Note { Sequence = 2, Text = "a fraction later", CreatedOn = tenAm.AddMilliseconds(120) },
            new Note { Sequence = 3, Text = "a day earlier", CreatedOn = tenAm.AddDays(-1) }
        ]);
        var source = new QuerySource(
            "Note",
            "notes",
            [
                new QueryField("Sequence", "Sequence", QueryFieldType.Integer),
                new QueryField("CreatedOn", "CreatedOn", QueryFieldType.DateTime)
            ]);

        async Task<int[]> Sequences(FilterOperator op, string value)
        {
            var query = QueryTranslator.Translate(
                new QueryModel
                {
                    Source = "Note",
                    Columns = ["Sequence"],
                    Filter = new FilterGroup { Children = [new FilterCondition { Field = "CreatedOn", Operator = op, Value = value }] },
                    Sort = [new QuerySort("Sequence")]
                },
                source,
                QueryDialect.Cosmos);
            var definition = new QueryDefinition(query.Command!.Select);
            foreach (var parameter in query.Command.Parameters)
                definition.WithParameter("@" + parameter.Name, parameter.Value);
            using var client = host.Client();
            using var iterator = client.GetContainer(host.DatabaseName, "notes").GetItemQueryIterator<JObject>(definition);
            return [.. (await iterator.ReadNextAsync(token)).Select(item => (int)item["Sequence"]!)];
        }

        Assert.Equal(new[] { 1 }, await Sequences(FilterOperator.Equals, "2026-11-26T10:00:00Z"));
        Assert.Equal(new[] { 1 }, await Sequences(FilterOperator.Equals, "2026-11-26T10:00:00"));
        Assert.Equal(new[] { 2 }, await Sequences(FilterOperator.Equals, "2026-11-26T10:00:00.12Z"));
        Assert.Equal(new[] { 1, 2 }, await Sequences(FilterOperator.GreaterThanOrEqual, "2026-11-26T10:00:00Z"));
        Assert.Equal(new[] { 3 }, await Sequences(FilterOperator.LessThan, "2026-11-26T10:00:00Z"));

        // Stored at a fixed width, so text order is time order for LINQ too.
        Assert.Equal(
            new[] { 3, 1, 2 },
            host.Provider.Find<Note>(q => q.OrderBy(n => n.CreatedOn).ToList()).Select(n => n.Sequence));
        using var raw = host.Client();
        using var iterator = raw.GetContainer(host.DatabaseName, "notes")
            .GetItemQueryStreamIterator(new QueryDefinition("SELECT VALUE c.CreatedOn FROM c WHERE c.Sequence = 1"));
        using var response = await iterator.ReadNextAsync(token);
        using var reader = new StreamReader(response.Content);
        Assert.Contains("\"2026-11-26T10:00:00.0000000Z\"", await reader.ReadToEndAsync(token));
    }
}
