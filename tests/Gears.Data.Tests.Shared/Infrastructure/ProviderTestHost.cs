using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Gears.Data.Tests;

/// <summary>
/// A self-contained container for one provider under test: settings, DI registration, logging
/// captured in <see cref="Log"/>, and the builder/provider/data source/file store resolved from
/// it. Each provider's test project derives one; the shared suites only talk to this type.
/// </summary>
public abstract class ProviderTestHost : IDisposable
{
    private readonly ServiceProvider _services;

    /// <summary>
    /// Builds the container. <paramref name="configure"/> runs on the provider's default test
    /// settings before registration; <paramref name="minimumLevel"/> is the lowest level logged
    /// (Trace by default, Information for performance runs so logging doesn't skew timings).
    /// </summary>
    protected ProviderTestHost(Action<DatabaseSettings>? configure, LogLevel minimumLevel = LogLevel.Trace)
    {
        Log = new TestLog();
        Settings = CreateSettings();
        configure?.Invoke(Settings);
        var services = new ServiceCollection();
        services.AddLogging(b => b
            .ClearProviders()
            .SetMinimumLevel(minimumLevel)
            // EF's own Debug/Trace output is very chatty; its per-command timings are Information.
            // Performance runs (Information and up) drop those too: they cost 10-30% per row.
            .AddFilter("Microsoft", minimumLevel >= LogLevel.Information ? LogLevel.Warning : LogLevel.Information)
            .AddProvider(Log));
        Register(services, Settings);
        _services = services.BuildServiceProvider();
    }

    /// <summary>A short provider name for performance results (e.g. <c>Sqlite</c>).</summary>
    public abstract string ProviderName { get; }

    /// <summary>The settings the provider was registered with.</summary>
    public DatabaseSettings Settings { get; }

    /// <summary>Every log entry written through the container's logger factory.</summary>
    public TestLog Log { get; }

    /// <summary>The container.</summary>
    public IServiceProvider Services => _services;

    /// <summary>The data source provider (service) for <see cref="ITestRecord"/>.</summary>
    public abstract IDataSourceProvider<ITestRecord, Key> Provider { get; }

    /// <summary>The builder for the <see cref="ITestRecord"/> data source.</summary>
    public abstract IDataSourceBuilder Builder { get; }

    /// <summary>The builder for the provider's file store, or <see langword="null"/> for providers without one.</summary>
    public abstract IDataSourceBuilder? FileStoreBuilder { get; }

    /// <summary>
    /// Whether changes to a fetched record are saved when its data source is disposed, and
    /// <see cref="IRecord.Version"/> is incremented on update (EF's change tracking). Suites skip
    /// tests that rely on it when it's <see langword="false"/>.
    /// </summary>
    public virtual bool TracksChanges => true;

    /// <summary>Whether the provider has a file store (see <see cref="FileStoreBuilder"/>).</summary>
    public bool HasFileStore => FileStoreBuilder != null;

    /// <summary>
    /// Whether the file store keeps content as <see cref="DataChunk"/> records (the shared chunked
    /// engine), so chunk-level checks apply; <see langword="false"/> for native file storage.
    /// </summary>
    public virtual bool StoresFileChunks => true;

    /// <summary>Whether the provider logs the commands it runs (see <see cref="CommandLogCategory"/>).</summary>
    public virtual bool LogsCommands => true;

    /// <summary>The log category the provider's commands are logged under: EF's <c>Database.Command</c> by default.</summary>
    public virtual string CommandLogCategory => "Microsoft.EntityFrameworkCore.Database.Command";

    /// <summary>Whether <see cref="IDataSourceBuilder.GenerateCreateScript"/> produces SQL, with tables and indexes.</summary>
    public virtual bool GeneratesSql => true;

    /// <summary>
    /// Whether navigations between records (<c>DbHasOne</c>/<c>DbHasMany</c>) are stored and can be
    /// loaded with <c>Include</c>. Owned types don't count: they're stored with their owner.
    /// </summary>
    public virtual bool SupportsNavigations => true;

    /// <summary>
    /// Whether deleting a parent deletes its required dependents without the caller loading them.
    /// False for DuckDB: it has no cascades, and EF can't cascade on the client either, since DuckDB
    /// refuses to delete a referenced row in the same transaction as the rows referencing it.
    /// </summary>
    public virtual bool CascadesDeletesInDatabase => true;

    /// <summary>
    /// Whether deleting an optional parent can clear its dependents' foreign keys. False for DuckDB,
    /// which refuses to change the foreign key of a row that other rows reference.
    /// </summary>
    public virtual bool SupportsDetachingDependents => true;

    /// <summary>
    /// Whether the provider's ordinary table type enforces the unique indexes declared with
    /// <see cref="DbIndexAttribute"/>.
    /// </summary>
    public virtual bool EnforcesUniqueIndexes => true;

    /// <summary>
    /// Whether <see cref="DbVersionAttribute"/> is a concurrency token, so an update from a stale
    /// copy of a record is refused (<c>DbUpdateConcurrencyException</c>). False by default: SQLite
    /// and MySql don't map it, and the LiteDb, Csv and Spreadsheet sources don't check it.
    /// </summary>
    public virtual bool DetectsConcurrencyConflicts => false;

    /// <summary>Whether the physical store (database file, database, ...) currently exists.</summary>
    public abstract bool StoreExists { get; }

    /// <summary>Opens a new <see cref="ITestRecord"/> data source. The caller disposes it.</summary>
    public abstract IDatabaseSource<ITestRecord, Key> OpenDataSource();

    /// <summary>
    /// Loads customers with their orders and order lines. Relational hosts add
    /// <c>AsSplitQuery()</c>, which needs EF Relational, so the shared sources don't reference it.
    /// </summary>
    public virtual IQueryable<Customer> WithOrdersAndLines(IQueryable<Customer> customers)
        => customers.Include(c => c.Orders).ThenInclude(o => o.Lines);

    /// <summary>Opens a new file store. The caller disposes it.</summary>
    public IFileStore OpenFileStore() => Provider.OpenFileStore();

    /// <summary>Creates fresh data source and file store tables, failing the test if either step fails.</summary>
    public ProviderTestHost CreateDatabase()
    {
        Assert.True(Builder.CreateDatabase(true).IsSuccess, "Creating the data source's database failed.");
        if (FileStoreBuilder != null)
            Assert.True(FileStoreBuilder.CreateDatabase(false).IsSuccess, "Creating the file store's tables failed.");
        return this;
    }

    /// <summary>The provider's default test settings (connection string, mode, ...).</summary>
    /// <summary>
    /// The provider for the external test models (<see cref="IExternalTestRecord"/>), on the same
    /// store as an existing database; <see langword="null"/> when the host has none, and
    /// <see cref="ExternalRecordTestsBase"/> skips.
    /// </summary>
    public virtual IDataSourceProvider<IExternalTestRecord, Key>? ExternalProvider => null;

    /// <summary>The statements making the external test tables and view, in the provider's own SQL.</summary>
    public virtual IReadOnlyList<string> ExternalTables => [];

    /// <summary>An external test table's name as SQL names it: in the <c>crm</c> schema where the provider has schemas.</summary>
    public virtual string ExternalTable(string table) => table;

    /// <summary>A column name as raw provider SQL writes it in a shared external-record test.</summary>
    public virtual string ExternalColumn(string column) => column;

    /// <summary>Runs a statement against the store, below Gears.Data.</summary>
    public virtual void Execute(string sql) => throw new NotSupportedException($"{ProviderName}'s test host doesn't run SQL.");

    /// <summary>
    /// The provider for the external document models (<see cref="IExternalDocumentRecord"/>), on the
    /// same store as an existing database; <see langword="null"/> when the host has none, and
    /// <see cref="ExternalDocumentTestsBase"/> skips.
    /// </summary>
    public virtual IDataSourceProvider<IExternalDocumentRecord, Key>? DocumentProvider => null;

    /// <summary>
    /// Whether an update keeps the fields of an embedded document its model doesn't map. EF's
    /// MongoDB provider writes a changed embedded document whole; top-level fields are kept by both.
    /// </summary>
    public virtual bool KeepsUnmappedEmbeddedFields => true;

    /// <summary>Writes a document (extended JSON: <c>$oid</c>, <c>$numberDecimal</c>) into a collection, below Gears.Data.</summary>
    public virtual void InsertDocument(string collection, string json) => throw new NotSupportedException($"{ProviderName}'s test host doesn't write documents.");

    /// <summary>
    /// A collection's document by its <c>_id</c> (as JSON: <c>{"$oid":"…"}</c>, <c>"NZ"</c>, <c>42</c>),
    /// read below Gears.Data: each value by its path (<c>ship_to.city</c>, <c>lines.0.sku</c>) as
    /// <c>Type:value</c> (<c>Int32:7</c>, <c>ObjectId:65a1…</c>).
    /// </summary>
    public virtual IReadOnlyDictionary<string, string> Document(string collection, string idJson) => throw new NotSupportedException($"{ProviderName}'s test host doesn't read documents.");

    /// <summary>Settings for the external data source: the same store as <paramref name="settings"/>, as an existing database.</summary>
    protected static DatabaseSettings ExternalSettings(DatabaseSettings settings)
        => new DatabaseSettings()
            .UseConnection(settings.ConnectionString, settings.DatabaseName)
            .UseExistingDatabase();

    protected abstract DatabaseSettings CreateSettings();

    /// <summary>Registers the provider for <see cref="ITestRecord"/> with <paramref name="settings"/>.</summary>
    protected abstract void Register(IServiceCollection services, DatabaseSettings settings);

    /// <inheritdoc/>
    public virtual void Dispose()
    {
        _services.Dispose();
        GC.SuppressFinalize(this);
    }
}
