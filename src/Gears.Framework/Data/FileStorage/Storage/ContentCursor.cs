using System.Globalization;

namespace Gears.Data;

/// <summary>A listing cursor that's an offset: how many entries came before the next page.</summary>
internal static class ContentCursor
{
    /// <summary>How many to skip for the cursor; 0 for none.</summary>
    /// <exception cref="ArgumentException">The cursor isn't one this listing made.</exception>
    public static int Skip(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
            return 0;
        return int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var skip)
            ? skip
            : throw new ArgumentException($"'{cursor}' isn't a cursor this listing gave.", nameof(cursor));
    }

    /// <summary>The cursor for the page after one that skipped <paramref name="skip"/> and took <paramref name="taken"/>.</summary>
    public static string Next(int skip, int taken) => (skip + taken).ToString(CultureInfo.InvariantCulture);
}
