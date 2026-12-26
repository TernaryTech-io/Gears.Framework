namespace Gears.Data.Tests;

/// <summary>
/// CRUD through <see cref="IDataSourceProvider{TRecord, TKey}"/>, which opens, uses and disposes
/// a fresh data source per call - the way application code uses the library.
/// </summary>
public abstract class ProviderTestsBase : ProviderSuite
{
    private IDataSourceProvider<ITestRecord, Key> Provider => Host.Provider;

    [Fact]
    public void Insert_Fetch_Update_Delete_RoundTrip()
    {
        var note = Provider.Insert(new Note { Sequence = 1, Text = "one" });
        Assert.False(note.Id.IsNull);

        note.Text = "uno";
        Provider.Update(note);
        Assert.Equal("uno", Provider.Fetch<Note>(note.Id).Text);

        Provider.Delete<Note>(note.Id);
        Assert.Empty(Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void Insert_WithAction_BuildsAndSavesRecord()
    {
        var note = Provider.Insert<Note>(n => { n.Sequence = 9; n.Text = "built"; });
        Assert.Equal("built", Provider.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void InsertMany_FetchMany_DeleteMany()
    {
        var notes = Provider.Insert(Enumerable.Range(1, 10).Select(i => new Note { Sequence = i }).ToList()).ToList();
        var ids = notes.Select(n => n.Id).ToList();

        Assert.Equal(10, Provider.Fetch<Note>(ids).Count());

        Provider.Delete<Note>(ids.Take(4));
        Assert.Equal(6, Provider.Find<Note>(q => q.ToList()).Count());

        Provider.Delete<Note>(notes.Skip(4));
        Assert.Empty(Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void Upsert_InsertsThenUpdates()
    {
        var note = Provider.Upsert(new Note { Sequence = 1, Text = "a" });
        note.Text = "b";
        Provider.Upsert(note);

        var stored = Assert.Single(Provider.Find<Note>(q => q.ToList()));
        Assert.Equal("b", stored.Text);
    }

    [Fact]
    public void Find_FirstOrDefault_ReturnsNullWhenMissing()
    {
        Provider.Insert(new Note { Sequence = 1 });
        Assert.Null(Provider.Find<Note>(q => q.FirstOrDefault(n => n.Sequence == 999)));
        Assert.NotNull(Provider.Find<Note>(q => q.FirstOrDefault(n => n.Sequence == 1)));
    }

    [Fact]
    public void Update_WithQuery_ModifiesTrackedRecords()
    {
        Provider.Insert(Enumerable.Range(1, 3).Select(i => new Note { Sequence = i, Text = "old" }).ToList());

        Provider.Update<Note>(q =>
        {
            var all = q.ToList();
            all.ForEach(n => n.Text = "new");
            return all;
        });

        Assert.All(Provider.Find<Note>(q => q.ToList()), n => Assert.Equal("new", n.Text));
    }

    [Fact]
    public async Task Async_Operations_RoundTrip()
    {
        var note = await Provider.InsertAsync(new Note { Sequence = 1, Text = "async" }, Token);
        Assert.Equal("async", (await Provider.FetchAsync<Note>(note.Id, Token)).Text);

        note.Text = "async-2";
        await Provider.UpdateAsync(note, Token);
        await Provider.UpsertAsync(new Note { Sequence = 2 }, Token);
        Assert.Equal(2, Provider.Find<Note>(q => q.ToList()).Count());

        await Provider.DeleteAsync<Note>(note.Id, Token);
        var remaining = Assert.Single(Provider.Find<Note>(q => q.ToList()));
        Assert.Equal(2, remaining.Sequence);
    }

    [Fact]
    public void NonGeneric_Overloads_DispatchByRuntimeType()
    {
        IDataSourceProvider provider = Provider;
        IRecord note = new Note { Sequence = 3, Text = "dyn" };
        provider.Insert(note);

        var fetched = Assert.IsType<Note>(provider.Fetch(typeof(Note), note.Id));
        Assert.Equal("dyn", fetched.Text);

        // A lone key collection must bind as one argument, not as the params array.
        var many = provider.Fetch(typeof(Note), new IKey[] { note.Id }).ToList();
        Assert.Single(many);

        provider.Delete(typeof(Note), note.Id);
        Assert.Empty(Provider.Find<Note>(q => q.ToList()));
    }

    [Fact]
    public void Operations_AreLogged()
    {
        Assert.SkipUnless(Host.LogsCommands, "The provider doesn't log commands.");
        Provider.Insert(new Note { Sequence = 1 });
        Assert.Contains(Host.Log.Entries, e => e.Category.StartsWith(Host.CommandLogCategory, StringComparison.Ordinal));
    }
}
