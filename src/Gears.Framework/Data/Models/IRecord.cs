namespace Gears.Data;

/// <summary>
/// The default base class for records: a <see cref="Data.Key"/> id, a <see cref="Data.Version"/>
/// and a concurrency timestamp.
/// </summary>
public class RecordBase : IRecord
{
    /// <inheritdoc/>
    [Key]
    [DbColumn()]
    public Key Id { get; set; } = null!;

    /// <inheritdoc/>
    public Version Version { get; set; }

    /// <inheritdoc/>
    [DbVersion]
    public object TimeStamp { get; set; } = null!;
}

/// <summary>
/// The base shape of every record managed by Gears.Data. Record interfaces served by a data
/// source should extend this interface rather than redeclare its members.
/// </summary>
public interface IRecord
{
    /// <summary>The record's key. <see langword="null"/> (or a null <see cref="Data.Key"/>) until the record is first saved.</summary>
    Key Id { get; set; }

    /// <summary>Who created and last updated the record, when, and how many times it has been updated.</summary>
    Version Version { get; set; }

    /// <summary>A concurrency token maintained by the data source.</summary>
    object TimeStamp { get; set; }
}

/// <summary>
/// Alternative base when a guid key is needed.
/// </summary>
public abstract class GuidRecordBase : RecordBase, IGuidRecord
{
    /// <summary>The record's key, as a <see cref="Guid"/>.</summary>
    [Key]
    public new Guid Id
    {
        get => base.Id.GuidValue;
        set => base.Id = value;
    }
}

/// <summary>
/// Alternative base when long key is needed.
/// </summary>
public abstract class LongRecordBase : RecordBase, ILongRecord
{
    /// <summary>The record's key, as a <see cref="long"/>.</summary>
    [Key]
    public new long Id
    {
        get => base.Id.LongValue;
        set => base.Id = value;
    }
}

/// <summary>
/// A record keyed by a <see cref="long"/>.
/// </summary>
public interface ILongRecord : IRecord
{
}

/// <summary>
/// A record keyed by a <see cref="Guid"/>.
/// </summary>
public interface IGuidRecord : IRecord
{
}
