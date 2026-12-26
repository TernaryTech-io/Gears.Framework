using Gears.Data.Types;

namespace Gears.Data;

/// <summary>
/// How a property's value is displayed: as currency, a percentage, a date and so on. A hint for
/// UIs and file formats (spreadsheet number formats); it has no effect on how the value is stored.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbFormatAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DbFormatAttribute"/> class.
    /// </summary>
    /// <param name="format">The display format.</param>
    public DbFormatAttribute(DataTypeFormat format)
    {
        Format = format;
    }

    /// <summary>The display format.</summary>
    public DataTypeFormat Format { get; }
}
