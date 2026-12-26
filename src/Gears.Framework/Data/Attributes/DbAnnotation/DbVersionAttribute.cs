namespace Gears.Data;

/// <summary>
/// Marks a property as the record's concurrency/version token. Properties carrying this
/// attribute are skipped when a record is cloned (see <see cref="ReflectionExtensions.Clone{TRecord}"/>).
/// </summary>
public class DbVersionAttribute : Attribute
{
}
