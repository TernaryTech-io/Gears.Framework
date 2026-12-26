using Microsoft.EntityFrameworkCore;
using Gears.Data.Query;

namespace Gears.Data.DuckDb.Tests;

public sealed class DuckDbSpecificTests
{
    [Fact]
    public void Capabilities_are_relational_file_and_schema_aware()
    {
        Assert.True(DataSourceProvider.DuckDb.SupportsSchemas());
        Assert.Equal("main", DataSourceProvider.DuckDb.DefaultSchema());
        Assert.True(DataSourceProvider.DuckDb.SupportsMigrations());
        Assert.True(DataSourceProvider.DuckDb.SupportsNavigations());
        Assert.True(DataSourceProvider.DuckDb.HasFlag(DataSourceProvider.File));
    }

    [Fact]
    public void Generated_types_and_script_match_duckdb()
    {
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        using var db = (DuckDbTestDb)host.OpenDataSource();
        var customer = db.Model.FindEntityType(typeof(Customer))!;
        Assert.Equal("BLOB", customer.FindProperty(nameof(IRecord.Id))!.GetColumnType());
        Assert.Equal("BIGINT", customer.FindProperty(nameof(IRecord.TimeStamp))!.GetColumnType());

        var script = host.Builder.GenerateCreateScript();
        Assert.Contains("CREATE TABLE", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("BLOB", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Plain_in_memory_database_is_refused()
    {
        // Each connection to a plain :memory: database gets its own empty one, and every call
        // opens a connection: CreateDatabase's tables would be gone by the first Insert.
        var error = Assert.Throws<TernaryDataSettingsException>(() => new DuckDbTestHost(settings =>
            settings.UseConnection("Data Source=:memory:")));
        Assert.Contains("cache=shared", error.ToString());
    }

    [Fact]
    public void Shared_in_memory_database_keeps_data_across_calls_until_the_host_is_disposed()
    {
        const string shared = "Data Source=:memory:?cache=shared";
        Key id;
        using (var host = new DuckDbTestHost(settings => settings.UseConnection(shared)))
        {
            Assert.True(host.Builder.CreateDatabase(false).IsSuccess);
            Assert.Null(((DuckDbDataSourceBuilder<DuckDbTestDb>)host.Builder).DatabaseFilePath);
            id = host.Provider.Insert(new Note { Sequence = 1, Text = "in memory" }).Id;
            Assert.Equal("in memory", host.Provider.Fetch<Note>(id).Text);
            var note = host.Provider.Fetch<Note>(id);
            note.Text = "updated";
            host.Provider.Update(note);
            Assert.Equal("updated", host.Provider.Fetch<Note>(id).Text);
        }

        // The factory's anchor connection closed with the first host's services: a new one is empty.
        using var next = new DuckDbTestHost(settings => settings.UseConnection(shared));
        Assert.True(next.Builder.CreateDatabase(false).IsSuccess);
        Assert.Empty(next.Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void Read_only_connections_are_detected_and_refuse_drops()
    {
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        var note = host.Provider.Insert(new Note { Sequence = 1, Text = "kept" });

        using var reader = new DuckDbTestHost(settings =>
            settings.UseConnection(host.Settings.ConnectionString + ";access_mode=READ_ONLY"));
        var builder = (DuckDbDataSourceBuilder<DuckDbTestDb>)reader.Builder;
        Assert.True(builder.IsReadOnlyConnection);
        Assert.Equal("kept", reader.Provider.Fetch<Note>(note.Id).Text);
        Assert.Equal(BuildResultStatus.Refused, builder.DeleteTables().Status);
        Assert.Equal(BuildResultStatus.Refused, builder.DeleteDatabase().Status);
        Assert.ThrowsAny<Exception>(() => reader.Provider.Insert(new Note { Sequence = 2, Text = "refused" }));
    }

    [Fact]
    public void Connection_string_values_may_contain_equals_signs()
    {
        var connection = new DuckDbConnectionString("Data Source=:memory:?cache=shared; access_mode = READ_ONLY");
        Assert.True(connection.IsSharedMemory);
        Assert.False(connection.IsPrivateMemory);
        Assert.True(connection.IsReadOnly);
        Assert.True(new DuckDbConnectionString("DataSource=:memory:").IsPrivateMemory);
    }

    [Fact]
    public void DeleteDatabase_succeeds_right_after_crud()
    {
        // DuckDB.NET has no pool: the file closes with the last connection, so nothing is held.
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        var note = host.Provider.Insert(new Note { Sequence = 1, Text = "x" });
        host.Provider.Fetch<Note>(note.Id);

        Assert.Equal(BuildResultStatus.Succeeded, host.Builder.DeleteDatabase().Status);
        Assert.False(File.Exists(host.DatabasePath));
    }

    [Fact]
    public async Task Async_provider_calls_never_save_synchronously()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = new DuckDbTestHost(settings => settings.AdditionalProperties[DuckDbTestHost.RefuseSyncSaves] = "true");
        host.Builder.CreateDatabase(false);
        var provider = host.Provider;

        var note = await provider.InsertAsync(new Note { Sequence = 1, Text = "one" }, token);
        await provider.InsertAsync([new Note { Sequence = 2, Text = "two" }], token);
        var fetched = await provider.FetchAsync<Note>(note.Id, token);
        fetched.Text = "updated";
        await provider.UpdateAsync(fetched, token);
        await provider.UpsertAsync(new Note { Sequence = 3, Text = "three" }, token);
        Assert.Equal("updated", (await provider.FetchAsync<Note>(note.Id, token)).Text);
        await provider.DeleteAsync<Note>(note.Id, token);

        var dynamic = (DuckDbTestProvider)provider;
        IRecord record = await dynamic.InsertAsync((IRecord)new Note { Sequence = 4, Text = "four" }, token);
        await dynamic.UpdateAsync(record, token);
        await dynamic.DeleteAsync(typeof(Note), record.Id, token);

        Assert.Equal(2, (await provider.FindAsync<Note>((q, _) => Task.FromResult<IEnumerable<Note>>(q.ToList()), token)).Count());
        // The interceptor is real: a synchronous save is refused.
        Assert.Throws<InvalidOperationException>(() => provider.Insert(new Note { Sequence = 5, Text = "sync" }));
    }

    [Fact]
    public void Declared_indexes_on_foreign_keys_are_kept_and_convention_ones_removed()
    {
        var settings = new DatabaseSettings { Provider = DataSourceProvider.DuckDb, AutoConfigure = true }
            .UseConnection("Data Source=model-only.duckdb");
        var options = new DbContextOptionsBuilder();
        DuckDbBuilderExtensions.ApplyDefaults(settings, options);
        using var db = new DuckDbIndexDb(settings, options.Options, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        var badge = db.Model.FindEntityType(typeof(Badge))!;
        var declared = Assert.Single(badge.GetIndexes(), index => index.Properties.Single().Name == nameof(Badge.HolderId));
        Assert.True(declared.IsUnique);
        Assert.Equal("ux_badges_holder", declared.GetDatabaseName());

        using var host = new DuckDbTestHost();
        using var testDb = (DuckDbTestDb)host.OpenDataSource();
        var order = testDb.Model.FindEntityType(typeof(Order))!;
        Assert.DoesNotContain(order.GetIndexes(), index => index.Properties.Any(p => p.Name == "CustomerId"));
    }

    [Fact]
    public void Uuid_list_owned_types_and_raw_blob_query_round_trip()
    {
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        var person = new Person
        {
            Name = "Rae",
            HomeAddress = new Address { City = "Dublin", Street = "Main" },
            Phones = [new PhoneNumber { Kind = "mobile", Number = "1" }],
            Tags = ["analytics", "duck"]
        };
        host.Provider.Insert(person);

        var loaded = host.Provider.Fetch<Person>(person.Id);
        Assert.Equal("Dublin", loaded.HomeAddress.City);
        Assert.Equal(["analytics", "duck"], loaded.Tags);
        using var connection = host.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM main.people WHERE \"Id\" = $id";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = person.Id.ToByteArray();
        command.Parameters.Add(parameter);
        Assert.Equal(1L, command.ExecuteScalar());
    }

    [Fact]
    public void Translated_skip_without_take_executes()
    {
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        host.Provider.Insert([.. Enumerable.Range(1, 5).Select(i => new Note { Sequence = i, Text = $"n{i}" })]);
        var source = new QuerySource("Note", "notes", [new QueryField("Sequence", "Sequence", QueryFieldType.Integer)]);
        var translated = QueryTranslator.Translate(
            new QueryModel { Source = "Note", Columns = ["Sequence"], Sort = [new QuerySort("Sequence")], Skip = 3 },
            source,
            QueryDialect.DuckDb);

        using var connection = host.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = translated.Command!.Select;
        using var reader = command.ExecuteReader();
        List<int> sequences = [];
        while (reader.Read())
            sequences.Add(Convert.ToInt32(reader.GetValue(0)));
        Assert.Equal([4, 5], sequences);
    }

    [Fact]
    public void Translated_query_executes_with_duckdb_net_parameters()
    {
        using var host = new DuckDbTestHost();
        host.Builder.CreateDatabase(false);
        host.Provider.Insert(
        [
            new Note { Sequence = 1, Text = "alpha" },
            new Note { Sequence = 2, Text = "beta" }
        ]);
        var source = new QuerySource(
            "Note",
            "notes",
            [
                new QueryField("Text", "Text", QueryFieldType.Text),
                new QueryField("Sequence", "Sequence", QueryFieldType.Integer)
            ]);
        var translated = QueryTranslator.Translate(
            new QueryModel
            {
                Source = "Note",
                Columns = ["Sequence"],
                Filter = new FilterGroup
                {
                    Children =
                    [
                        new FilterCondition
                        {
                            Field = "Text",
                            Operator = FilterOperator.StartsWith,
                            Value = "b"
                        }
                    ]
                }
            },
            source,
            QueryDialect.DuckDb);

        using var connection = host.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = translated.Command!.Select;
        foreach (var item in translated.Command.Parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = item.Name;
            parameter.Value = item.Value;
            command.Parameters.Add(parameter);
        }
        Assert.Equal(2, Convert.ToInt64(command.ExecuteScalar()));
    }

    [Fact]
    public void Migrations_scaffold_support_is_available()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gears-duckdb-migrations", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var host = new DuckDbTestHost(settings =>
        {
            settings.Migrations.Enabled = true;
            settings.Migrations.Folder = folder;
        });
        try
        {
            var result = ((IEntityFrameworkDataSourceBuilder)host.Builder).CreateMigration("Initial");
            Assert.True(result.IsSuccess, result.ToString());
            Assert.NotEmpty(Directory.GetFiles(folder, "*.cs"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}

/// <summary>A one-to-one whose foreign key carries a declared unique index.</summary>
public interface IDuckDbIndexRecord : IRecord
{
}

[DbTable("badge_holders")]
public class BadgeHolder : RecordBase, IDuckDbIndexRecord
{
    public string Name { get; set; } = string.Empty;
}

[DbTable("badges")]
public class Badge : RecordBase, IDuckDbIndexRecord
{
    [DbIndex(Unique = true, Name = "ux_badges_holder")]
    public Key? HolderId { get; set; }

    [DbHasOne(InverseRelation = DbRelationType.SingleSided, ForeignKey = nameof(HolderId))]
    public BadgeHolder? Holder { get; set; }
}

public sealed class DuckDbIndexDb : DuckDbDataSource<DuckDbIndexDb, IDuckDbIndexRecord>
{
    public DuckDbIndexDb(DatabaseSettings settings, DbContextOptions options, Microsoft.Extensions.Logging.ILogger logger)
        : base(settings, options, logger)
    {
    }
}
