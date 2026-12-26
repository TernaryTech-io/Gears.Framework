using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>
/// A <see cref="DataSourceProvider{TData, TRecord, TKey}"/> whose data source is an
/// Entity Framework Core <see cref="DbContext"/>.
/// </summary>
/// <typeparam name="TData">The EF Core data source type operations are delegated to.</typeparam>
/// <typeparam name="TRecord">The record interface (or base type) served by this provider.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public abstract class EFCoreProvider<TData, TRecord, TKey> : DataSourceProvider<TData, TRecord, TKey>
    where TData : DbContext, IDatabaseSource<TRecord, TKey>
    where TRecord : IRecord
    where TKey : class, IKey
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EFCoreProvider{TData, TRecord, TKey}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the provider.</param>
    /// <param name="contextFactory">The factory used to open data source instances.</param>
    public EFCoreProvider(ILogger logger, IDataSourceFactory contextFactory)
        : base(logger, contextFactory)
    {
    }
}
