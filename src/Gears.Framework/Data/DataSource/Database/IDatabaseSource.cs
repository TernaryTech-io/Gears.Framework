namespace Gears.Data;

/// <summary>
/// A strongly-typed data source backed by a database.
/// </summary>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
/// <typeparam name="TKey">The key type used to identify records.</typeparam>
public interface IDatabaseSource<TRecord, TKey> : IDataSource<TRecord, TKey>, IDatabaseSource
    where TRecord : IRecord
    where TKey : class, IKey
{
}

/// <summary>
/// A data source backed by a database.
/// </summary>
public interface IDatabaseSource : IDataSource, IDisposable
{    
    /// <summary>Returns the connection string used to reach the database.</summary>  
    string GetConnectionString();    
}
