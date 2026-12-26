namespace Gears.Data.Tests;

/// <summary>
/// CRUD directly against a data source instance (no provider in between), including the
/// "tracked until disposed" write semantics of the EF-backed sources.
/// </summary>
public abstract class DataSourceTestsBase : ProviderSuite
{
    [Fact]
    public void Update_FromAStaleCopy_IsRefused()
    {
        Assert.SkipUnless(Host.DetectsConcurrencyConflicts, "The provider doesn't check [DbVersion] as a concurrency token.");
        var note = Host.Provider.Insert(new Note { Sequence = 1, Text = "original" });
        var current = Host.Provider.Fetch<Note>(note.Id);
        var stale = Host.Provider.Fetch<Note>(note.Id);
        current.Text = "first";
        Host.Provider.Update(current);

        stale.Text = "stale";
        Assert.ThrowsAny<Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>(() => Host.Provider.Update(stale));
        Assert.Equal("first", Host.Provider.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public async Task UpdateAsync_FromAStaleCopy_IsRefused()
    {
        Assert.SkipUnless(Host.DetectsConcurrencyConflicts, "The provider doesn't check [DbVersion] as a concurrency token.");
        var token = TestContext.Current.CancellationToken;
        var note = await Host.Provider.InsertAsync(new Note { Sequence = 1, Text = "original" }, token);
        var current = await Host.Provider.FetchAsync<Note>(note.Id, token);
        var stale = await Host.Provider.FetchAsync<Note>(note.Id, token);
        current.Text = "first";
        await Host.Provider.UpdateAsync(current, token);

        stale.Text = "stale";
        await Assert.ThrowsAnyAsync<Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException>(() => Host.Provider.UpdateAsync(stale, token));
        Assert.Equal("first", (await Host.Provider.FetchAsync<Note>(note.Id, token)).Text);
    }

    [Fact]
    public void Insert_AssignsKey_AndPersistsOnDispose()
    {
        var note = new Note { Sequence = 1, Text = "hello" };
        using (var db = Host.OpenDataSource())
        {
            db.Insert(note);
            Assert.False(note.Id.IsNull);
        }

        using var read = Host.OpenDataSource();
        Assert.Equal("hello", read.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void Insert_Many_PersistsAll()
    {
        var notes = Enumerable.Range(1, 25).Select(i => new Note { Sequence = i, Text = $"n{i}" }).ToList();
        using (var db = Host.OpenDataSource())
            Assert.Equal(25, db.Insert(notes));

        using var read = Host.OpenDataSource();
        Assert.Equal(25, read.AsQueryable<Note>().Count());
        Assert.All(notes, n => Assert.False(n.Id.IsNull));
    }

    [Fact]
    public void Fetch_Missing_Throws()
    {
        using var db = Host.OpenDataSource();
        Assert.ThrowsAny<Exception>(() => db.Fetch<Note>(Key.NewKey()));
    }

    [Fact]
    public void Version_IsStampedOnInsert_AndIncrementedOnUpdate()
    {
        Assert.SkipUnless(Host.TracksChanges, "The provider doesn't track changes to fetched records.");
        var note = new Note { Sequence = 1, Text = "v1" };
        using (var db = Host.OpenDataSource())
            db.Insert(note);

        long first;
        using (var db = Host.OpenDataSource())
        {
            var stored = db.Fetch<Note>(note.Id);
            first = stored.Version.VersionNum;
            Assert.True(stored.Version.CreatedAt > DateTime.UtcNow.AddMinutes(-5));
            stored.Text = "v2";
        }

        using var read = Host.OpenDataSource();
        var updated = read.Fetch<Note>(note.Id);
        Assert.Equal("v2", updated.Text);
        Assert.Equal(first + 1, updated.Version.VersionNum);
    }

    [Fact]
    public void Update_DetachedRecord_Persists()
    {
        var note = new Note { Sequence = 1, Text = "before" };
        using (var db = Host.OpenDataSource())
            db.Insert(note);

        note.Text = "after";
        using (var db = Host.OpenDataSource())
            db.Update(note);

        using var read = Host.OpenDataSource();
        Assert.Equal("after", read.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void Update_WithTheTimeStampAsJsonGivesIt_Persists()
    {
        // A record read through an API and sent back: its row version comes back as JSON gives a
        // number (Gears.Data.Api reads it as a long), not as the provider's own type.
        var note = new Note { Sequence = 1, Text = "before" };
        using (var db = Host.OpenDataSource())
            db.Insert(note);
        Note read;
        using (var db = Host.OpenDataSource())
            read = db.Fetch<Note>(note.Id);
        if (read.TimeStamp is IConvertible number and not string)
            read.TimeStamp = Convert.ToInt64(number, System.Globalization.CultureInfo.InvariantCulture);

        read.Text = "after";
        using (var db = Host.OpenDataSource())
            db.Update(read);

        using var check = Host.OpenDataSource();
        Assert.Equal("after", check.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void Upsert_InsertsNew_ThenUpdatesExisting()
    {
        var note = new Note { Sequence = 1, Text = "first" };
        using (var db = Host.OpenDataSource())
            db.Upsert(note);
        Assert.False(note.Id.IsNull);

        note.Text = "second";
        using (var db = Host.OpenDataSource())
            db.Upsert(note);

        using var read = Host.OpenDataSource();
        Assert.Equal(1, read.AsQueryable<Note>().Count());
        Assert.Equal("second", read.Fetch<Note>(note.Id).Text);
    }

    [Fact]
    public void Delete_ByIdAndByRecord_RemovesRows()
    {
        var a = new Note { Sequence = 1 };
        var b = new Note { Sequence = 2 };
        var c = new Note { Sequence = 3 };
        using (var db = Host.OpenDataSource())
            db.Insert([a, b, c]);

        using (var db = Host.OpenDataSource())
            db.Delete<Note>(a.Id);
        using (var db = Host.OpenDataSource())
            db.Delete(db.Fetch<Note>(b.Id));

        using var read = Host.OpenDataSource();
        Assert.Equal([3], read.AsQueryable<Note>().Select(n => n.Sequence).ToList());
    }

    [Fact]
    public void Delete_ManyIds_RemovesOnlyThose()
    {
        var notes = Enumerable.Range(1, 5).Select(i => new Note { Sequence = i }).ToList();
        using (var db = Host.OpenDataSource())
            db.Insert(notes);

        using (var db = Host.OpenDataSource())
            db.Delete<Note>(notes.Take(3).Select(n => n.Id).ToList());

        using var read = Host.OpenDataSource();
        Assert.Equal([4, 5], read.AsQueryable<Note>().OrderBy(n => n.Sequence).Select(n => n.Sequence).ToList());
    }

    [Fact]
    public void AsQueryable_And_Query_FilterAndOrder()
    {
        using (var db = Host.OpenDataSource())
            db.Insert(Enumerable.Range(1, 10).Select(i => new Note { Sequence = i, Text = i % 2 == 0 ? "even" : "odd" }).ToList());

        using var read = Host.OpenDataSource();
        var evens = read.Query<Note>(q => q.Where(n => n.Text == "even").OrderByDescending(n => n.Sequence).ToList());
        Assert.Equal([10, 8, 6, 4, 2], evens.Select(n => n.Sequence));
        Assert.Equal(3, read.Query<Note>(q => q.FirstOrDefault(n => n.Sequence == 3))!.Sequence);
    }

    [Fact]
    public async Task InsertAsync_And_FetchAsync_RoundTrip()
    {
        var note = new Note { Sequence = 42, Text = "async" };
        using (var db = Host.OpenDataSource())
            await db.InsertAsync(note, Token);

        using var read = Host.OpenDataSource();
        var fetched = await read.FetchAsync<Note>(note.Id, Token);
        Assert.Equal("async", fetched.Text);
    }

    [Fact]
    public void NonGeneric_Overloads_DispatchByRuntimeType()
    {
        IRecord note = new Note { Sequence = 5, Text = "dispatched" };
        using (IDataSource db = Host.OpenDataSource())
            db.Insert(note);

        using (IDataSource db = Host.OpenDataSource())
        {
            var fetched = (Note)db.Fetch(typeof(Note), note.Id);
            Assert.Equal("dispatched", fetched.Text);
            var many = db.Fetch(typeof(Note), [note.Id]).ToList();
            Assert.Single(many);
        }

        using (IDataSource db = Host.OpenDataSource())
            db.Delete(typeof(Note), note.Id);

        using var read = Host.OpenDataSource();
        Assert.Equal(0, read.AsQueryable<Note>().Count());
    }
}
