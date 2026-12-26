using System.ComponentModel.DataAnnotations.Schema;

namespace Gears.Data;

/// <summary>
/// Excludes a property or field from being mapped to the data source.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbIgnoreAttribute : NotMappedAttribute
{
}
