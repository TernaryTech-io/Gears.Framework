using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace Gears.Data;

/// <summary>
/// The Entity Framework Core base every EF-backed provider (MsSql, PgSql, Sqlite, MongoDb)
/// derives from. A <see cref="DbContext"/> that implements <see cref="IDatabaseSource{TRecord, TKey}"/>,
/// stamps <see cref="IRecord.Version"/> on save, logs save results, saves pending changes on
/// dispose and, when <see cref="DataSourceSettings.AutoConfigure"/> is set, builds its model
/// from the <c>Db*</c> attributes on the record types.
/// </summary>
/// <typeparam name="TData">The concrete data source type deriving from this class.</typeparam>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public abstract partial class EFCoreDataSource<TData, TRecord, TKey> : DbContext, IDatabaseSource<TRecord, TKey>, IFileLinking
    where TData : DbContext, IDatabaseSource<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    /// <summary>The settings the data source was created with.</summary>
    protected readonly DatabaseSettings Settings;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreDataSource{TData, TRecord, TKey}"/> class.
    /// </summary>
    /// <param name="settings">The database settings.</param>
    /// <param name="options">The EF Core context options.</param>
    /// <param name="logger">The logger used by the data source.</param>
    public EFCoreDataSource(DatabaseSettings settings, DbContextOptions options, ILogger logger) : base(options)
    {
        _logger = logger;
        Settings = settings;
    }

    /// <summary>Not supported: a database data source has no file store. Open the provider's file store instead.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public IFileStore FileStore
        => throw new NotSupportedException($"{GetType().Name} is a database data source and has no file store; open the provider's file store instead.");

    /// <inheritdoc/>
    public bool ReadOnly => GetType().IsReadOnlyDataSource();

    /// <summary>
    /// The provider declared by the class's <see cref="DataSourceProviderAttribute"/>, or
    /// <see cref="DataSourceProvider.Database"/> when none is applied.
    /// </summary>
    public DataSourceProvider ProviderType => GetType().DataSourceProviderType() ?? DataSourceProvider.Database;

    /// <summary>The logger used by the data source.</summary>
    public ILogger Logger => _logger;

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        SaveChangesFailed += LogSaveErrors;
    }

    /// <inheritdoc/>
    public virtual bool TestConnection()
        => Database.CanConnect();

    /// <inheritdoc/>
    public virtual Task<bool> TestConnectionAsync(CancellationToken token = default)
        => Database.CanConnectAsync(token);

    /// <inheritdoc/>
    public string GetConnectionString()
        => Settings.ConnectionString;

    /// <inheritdoc/>
    public override int SaveChanges()
        => SaveChanges(true);

    /// <inheritdoc/>
    /// <remarks>Logs the number of entities written and how long the save took (Debug).</remarks>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ThrowIfReadOnlyChanges();
        UpdateTimestamps();
        var links = PendingLinks();
        var start = Stopwatch.GetTimestamp();
        var count = base.SaveChanges(acceptAllChangesOnSuccess);
        LogSaved(count, start);
        ApplyLinks(links);
        return count;
    }

    /// <inheritdoc/>
    /// <remarks>Logs the number of entities written and how long the save took (Debug).</remarks>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ThrowIfReadOnlyChanges();
        UpdateTimestamps();
        var links = PendingLinks();
        var start = Stopwatch.GetTimestamp();
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        LogSaved(count, start);
        ApplyLinks(links);
        return count;
    }

    /// <summary>
    /// Saves all changes made in this context to the database, retrying once after a short
    /// delay if the first attempt fails.
    /// </summary>
    /// <param name="token">A token to cancel the operation.</param>
    /// <returns>The number of state entries written to the database.</returns>
    public override async Task<int> SaveChangesAsync(CancellationToken token = default)
    {
        ThrowIfReadOnlyChanges();
        UpdateTimestamps();
        var links = PendingLinks();
        var start = Stopwatch.GetTimestamp();
        try
        {
            var count = await base.SaveChangesAsync(true, token);
            LogSaved(count, start);
            ApplyLinks(links);
            return count;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex.InnerException ?? ex, "{Message}", ex.InnerException?.Message ?? ex.Message);
            Logger.LogWarning("Retrying the failed save of {DataSource} in 2 seconds.", GetType().Name);
            await Task.Delay(2000, token);
            try
            {
                start = Stopwatch.GetTimestamp();
                var count = await base.SaveChangesAsync(true, token);
                LogSaved(count, start);
                ApplyLinks(links);
                return count;
            }
            catch (Exception e)
            {
                throw e.InnerException ?? e;
            }
        }
    }

    /// <inheritdoc/>
    public override ValueTask<TEntity?> FindAsync<TEntity>(params object?[]? keyValues) where TEntity : class
        => base.FindAsync<TEntity>(keyValues);

    /// <inheritdoc/>
    public override TEntity? Find<TEntity>(params object?[]? keyValues) where TEntity : class
        => base.Find<TEntity>(keyValues);

    /// <summary>
    /// Stamps a fresh <see cref="Version"/> on added records and increments it on modified ones.
    /// Called before every save; providers that maintain <see cref="IRecord.TimeStamp"/>
    /// themselves override it (calling the base).
    /// </summary>
    protected virtual void UpdateTimestamps()
    {
        foreach (var entry in ChangeTracker.Entries<IRecord>())
        {
            // An existing table has no Version column (see ExternalRecord).
            if (entry.Entity is ExternalRecord)
                continue;
            if (entry.State is EntityState.Added)
                entry.Entity.Version = DateTime.UtcNow;
            else if (entry.State is EntityState.Modified)
                // Version is a struct: Update() mutates a copy, so assign the result back.
                entry.Entity.Version = entry.Entity.Version.Update();
        }
    }

    /// <summary>
    /// Opens the file store in this data source's own database, for its records' File properties'
    /// links (File-Storage-Plan S5 step 1). Set by the factory that made it; null when the
    /// provider has no file store, and then nothing is linked.
    /// </summary>
    public Func<IFileStore>? LinksFileStore { get; set; }

    /// <summary>
    /// The File properties' changes in what's about to be saved: a new record's files, a changed
    /// one's (against its row as it is in the database, since an updated record may be detached),
    /// and a deleted one's. Empty for a file store, or when there's none to link in.
    /// </summary>
    private List<(EntityEntry Entry, IReadOnlyList<FileLinks.Change> Changes)> PendingLinks()
    {
        List<(EntityEntry, IReadOnlyList<FileLinks.Change>)> pending = [];
        if (LinksFileStore is null || this is IFileStore)
            return pending;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted) || entry.Entity is not IRecord record
                || !FileLinks.HasFiles(entry.Entity.GetType()))
                continue;
            var stored = entry.State == EntityState.Added ? null : entry.GetDatabaseValues();
            string? Before(string name) => stored?[name] as string;
            string? After(string name) => entry.State == EntityState.Deleted ? null : entry.Property(name).CurrentValue as string;
            // A new record's key is read after the save, when it has one.
            pending.Add((entry, [.. FileLinks.Of(entry.Entity.GetType(), record.Id?.ToString() ?? "", Before, After)]));
        }
        return pending;
    }

    /// <summary>Links and unlinks what <see cref="PendingLinks"/> found, once the records are saved.</summary>
    private void ApplyLinks(List<(EntityEntry Entry, IReadOnlyList<FileLinks.Change> Changes)> pending)
    {
        if (pending.Count == 0 || LinksFileStore is null)
            return;
        List<FileLinks.Change> changes = [];
        foreach (var (entry, list) in pending)
        {
            var key = ((IRecord)entry.Entity).Id?.ToString() ?? "";
            changes.AddRange(list.Select(c => c with { RecordKey = key }));
        }
        FileLinks.Apply(LinksFileStore, changes, Logger);
    }

    /// <summary>
    /// Refuses to save a read-only data source's changes (a record fetched and then changed, say):
    /// its write calls already refuse, and this catches what's changed on tracked records.
    /// </summary>
    /// <exception cref="ReadOnlyDataSourceException">The data source is read-only and has changes.</exception>
    private void ThrowIfReadOnlyChanges()
    {
        if (ReadOnly && ChangeTracker.HasChanges())
            throw new ReadOnlyDataSourceException($"The data source '{GetType().Name}' is marked readonly, so its changes can't be saved.");
    }

    /// <summary>
    /// Saves any pending changes, then disposes the context. A read-only data source's changes are
    /// discarded instead.
    /// </summary>
    public override void Dispose()
    {
        if (ChangeTracker.HasChanges())
        {
            if (ReadOnly)
            {
                Logger.LogWarning("{DataSource} is read-only: its unsaved changes were discarded.", GetType().Name);
                ChangeTracker.Clear();
            }
            else
                SaveChanges(true);
        }
        base.Dispose();
    }

    private void LogSaved(int count, long startTimestamp)
    {
        if (Logger.IsEnabled(LogLevel.Debug))
            Logger.LogDebug("{DataSource} saved {Count} entities in {ElapsedMs:F1} ms.", GetType().Name, count, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
    }

    internal void LogSaveErrors(object? sender, SaveChangesFailedEventArgs e)
    {
        Logger.LogError(e.Exception.InnerException ?? e.Exception, "{Message}", e.Exception.InnerException?.Message ?? e.Exception.Message);
    }
}
