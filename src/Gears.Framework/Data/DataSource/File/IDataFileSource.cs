namespace Gears.Data;

/// <summary>
/// A data source backed by a file (e.g. CSV, SQLite or LiteDB).
/// </summary>
public interface IDataFileSource : IDataSource
{
    /// <summary>The parsed connection string identifying the file.</summary>
    IFileConnectionString ConnectionString { get; }
}
