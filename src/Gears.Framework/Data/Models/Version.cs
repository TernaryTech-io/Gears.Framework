namespace Gears.Data;

/// <summary>
/// A record's audit and version information: who created and last updated it, when, and how
/// many times it has been updated. Compares and converts as either its <see cref="VersionNum"/>
/// (<see cref="long"/>) or its <see cref="UpdatedAt"/> (<see cref="DateTime"/>).
/// </summary>
public struct Version :
    IEquatable<Version>, IComparable<Version>,
    IEquatable<long>, IComparable<long>,
    IEquatable<DateTime>, IComparable<DateTime>
{
    // Environment.UserName is an OS lookup (~80 µs on Windows) and every constructor runs it -
    // including once per row when versions are deserialized - so read it once per process.
    private static readonly string CurrentUser = Environment.UserName;

    /// <summary>
    /// Creates a version with the given version number, stamped as created and updated now by
    /// the current user.
    /// </summary>
    /// <param name="value">The version number.</param>
    public Version(long value)
    {
        CreatedAt = DateTime.UtcNow;
        CreatedBy = CurrentUser;
        UpdatedAt = CreatedAt;
        UpdatedBy = CreatedBy;
        VersionNum = value;
    }

    /// <summary>
    /// Creates version 1, stamped as created and updated at <paramref name="value"/> by the
    /// current user.
    /// </summary>
    /// <param name="value">The creation time; converted to UTC.</param>
    public Version(DateTime value)
    {
        CreatedAt = value.ToUniversalTime();
        CreatedBy = CurrentUser;
        UpdatedAt = CreatedAt;
        UpdatedBy = CreatedBy;
        VersionNum = 1;
    }

    /// <summary>
    /// Creates version 1, stamped as created and updated now by the current user.
    /// </summary>
    public Version()
    {
        CreatedAt = DateTime.UtcNow;
        CreatedBy = CurrentUser;
        UpdatedAt = CreatedAt;
        UpdatedBy = CreatedBy;
        VersionNum = 1;
    }

    /// <summary>The user who created the record.</summary>
    public string CreatedBy { get; set; }

    /// <summary>When the record was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The user who last updated the record.</summary>
    public string UpdatedBy { get; set; }

    /// <summary>When the record was last updated (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>The number of times the record has been written, starting at 1.</summary>
    public long VersionNum { get; set; }

    /// <summary>
    /// Increments <see cref="VersionNum"/> and stamps the update as now by the current user.
    /// </summary>
    /// <returns>
    /// The updated version. <see cref="Version"/> is a struct: when called on a property's value,
    /// assign the result back to the property.
    /// </returns>
    public Version Update()
    {
        VersionNum++;
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = CurrentUser;
        return this;
    }

    /// <summary>
    /// Merges an incoming version: when <paramref name="version"/> is newer, <see cref="VersionNum"/>
    /// moves past both version numbers; the update is stamped as now by <paramref name="version"/>'s
    /// <see cref="UpdatedBy"/>.
    /// </summary>
    /// <param name="version">The incoming version.</param>
    /// <returns>The updated version (see <see cref="Update()"/> about assigning it back).</returns>
    public Version Update(Version version)
    {
        if (version > this)
            VersionNum = Math.Max(version.VersionNum, VersionNum) + 1;
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = version.UpdatedBy;
        return this;
    }

    /// <summary>Whether <see cref="VersionNum"/> equals <paramref name="other"/>.</summary>
    public readonly bool Equals(long other)
        => VersionNum == other;

    /// <summary>Compares <see cref="VersionNum"/> to <paramref name="other"/>.</summary>
    public readonly int CompareTo(long other)
        => VersionNum.CompareTo(other);

    /// <summary>Whether <see cref="UpdatedAt"/> equals <paramref name="other"/>, compared in UTC.</summary>
    public readonly bool Equals(DateTime other)
        => CompareTo(other) == 0;

    /// <summary>Compares <see cref="UpdatedAt"/> to <paramref name="other"/>, in UTC.</summary>
    public readonly int CompareTo(DateTime other)
        => UpdatedAt.ToUniversalTime().CompareTo(other.ToUniversalTime());

    /// <summary>Whether both versions have the same <see cref="UpdatedAt"/>, <see cref="VersionNum"/> and <see cref="UpdatedBy"/>.</summary>
    public readonly bool Equals(Version other)
        => UpdatedAt == other.UpdatedAt
            && VersionNum == other.VersionNum
            && UpdatedBy == other.UpdatedBy;

    /// <summary>
    /// Compares versions: earlier if either <see cref="UpdatedAt"/> or <see cref="VersionNum"/>
    /// is lower, later if either is higher, otherwise equal.
    /// </summary>
    public readonly int CompareTo(Version other)
    {
        if (UpdatedAt < other.UpdatedAt || VersionNum < other.VersionNum)
            return -1;
        if (UpdatedAt > other.UpdatedAt || VersionNum > other.VersionNum)
            return 1;
        return 0;
    }

    /// <summary>Creates a version with the given version number.</summary>
    public static implicit operator Version(long value) => new(value);
    /// <summary>Gets the <see cref="VersionNum"/>.</summary>
    public static implicit operator long(Version value) => value.VersionNum;
    /// <summary>Creates version 1 stamped at the given time.</summary>
    public static implicit operator Version(DateTime value) => new(value);
    /// <summary>Gets the <see cref="UpdatedAt"/> time.</summary>
    public static implicit operator DateTime(Version value) => value.UpdatedAt;
    /// <summary>Compares versions.</summary>
    public static bool operator <(Version left, Version right) => left.CompareTo(right) < 0;
    /// <summary>Compares versions.</summary>
    public static bool operator <=(Version left, Version right) => left.CompareTo(right) <= 0;
    /// <summary>Compares versions.</summary>
    public static bool operator >(Version left, Version right) => left.CompareTo(right) > 0;
    /// <summary>Compares versions.</summary>
    public static bool operator >=(Version left, Version right) => left.CompareTo(right) >= 0;
    /// <summary>Compares the version number.</summary>
    public static bool operator <(Version left, long right) => left.CompareTo(right) < 0;
    /// <summary>Compares the version number.</summary>
    public static bool operator <=(Version left, long right) => left.CompareTo(right) <= 0;
    /// <summary>Compares the version number.</summary>
    public static bool operator >(Version left, long right) => left.CompareTo(right) > 0;
    /// <summary>Compares the version number.</summary>
    public static bool operator >=(Version left, long right) => left.CompareTo(right) >= 0;
    /// <summary>Compares the last-updated time.</summary>
    public static bool operator <(Version left, DateTime right) => left.CompareTo(right) < 0;
    /// <summary>Compares the last-updated time.</summary>
    public static bool operator <=(Version left, DateTime right) => left.CompareTo(right) <= 0;
    /// <summary>Compares the last-updated time.</summary>
    public static bool operator >(Version left, DateTime right) => left.CompareTo(right) > 0;
    /// <summary>Compares the last-updated time.</summary>
    public static bool operator >=(Version left, DateTime right) => left.CompareTo(right) >= 0;
    /// <summary>Returns <paramref name="v"/> with its version number incremented and its update stamped (see <see cref="Update()"/>).</summary>
    public static Version operator ++(Version v)
        => v.Update();
}
