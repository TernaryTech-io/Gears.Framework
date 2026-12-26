namespace Gears.Data;

/// <summary>
/// Whether a data source's store is created and owned by the application, or already exists.
/// </summary>
public enum DataSourceMode
{
    /// <summary>
    /// The application builds the store from its record types and may drop and recreate it.
    /// </summary>
    NewDatabase,

    /// <summary>
    /// The store already exists. Builders never drop the database or a schema, whatever
    /// <see cref="ProtectionSettings"/> says.
    /// </summary>
    ExistingDatabase
}
