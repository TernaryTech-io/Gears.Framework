using System.ComponentModel.DataAnnotations;
using Gears.Data.Conversion.Extensions;
using Gears.Data.Types;

namespace Gears.Data;

/// <summary>
/// How table/collection and column/field names are derived from record types and properties.
/// Casing applies only to <em>derived</em> names: a name given explicitly with
/// <see cref="DbTableAttribute"/> or <see cref="DbColumnAttribute"/> is always used verbatim.
/// </summary>
public class NamingSettings
{
    /// <summary>
    /// The casing applied to table (or collection) names derived from record type names.
    /// Defaults to <see cref="CasingOption.None"/> (the type name as-is).
    /// </summary>
    [Display(GroupName = "Naming", Name = "Table casing", Description = "Casing for table names derived from record type names. Explicit [DbTable] names are used as-is.")]
    public CasingOption TableCasing { get; set; } = CasingOption.None;

    /// <summary>
    /// The casing applied to column (or field) names derived from property names.
    /// Defaults to <see cref="CasingOption.None"/> (the property name as-is).
    /// </summary>
    [Display(GroupName = "Naming", Name = "Column casing", Description = "Casing for column names derived from property names. Explicit [DbColumn] names are used as-is.")]
    public CasingOption ColumnCasing { get; set; } = CasingOption.None;

    /// <summary>
    /// Returns <paramref name="explicitName"/> when given, otherwise <paramref name="derivedName"/>
    /// with <see cref="TableCasing"/> applied.
    /// </summary>
    /// <param name="derivedName">The record type name.</param>
    /// <param name="explicitName">The name from <see cref="DbTableAttribute"/>, if any.</param>
    public string TableName(string derivedName, string? explicitName = null)
        => !string.IsNullOrEmpty(explicitName) ? explicitName : derivedName.ToCase(TableCasing);

    /// <summary>
    /// Returns <paramref name="explicitName"/> when given, otherwise <paramref name="derivedName"/>
    /// with <see cref="ColumnCasing"/> applied.
    /// </summary>
    /// <param name="derivedName">The property name.</param>
    /// <param name="explicitName">The name from <see cref="DbColumnAttribute"/>, if any.</param>
    public string ColumnName(string derivedName, string? explicitName = null)
        => !string.IsNullOrEmpty(explicitName) ? explicitName : derivedName.ToCase(ColumnCasing);
}
