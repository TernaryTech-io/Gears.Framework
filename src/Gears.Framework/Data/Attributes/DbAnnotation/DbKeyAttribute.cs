namespace Gears.Data;

/// <summary>
/// Marks a property as the record's key.
/// </summary>
/// <remarks>
/// <para>
/// Inside the <c>Gears.Data</c> namespace, <c>[Key]</c> resolves to this attribute rather than
/// <c>System.ComponentModel.DataAnnotations.KeyAttribute</c>.
/// </para>
/// <para>
/// On a <see cref="RecordBase"/> the key is always its <see cref="IRecord.Id"/>, a 12-byte
/// <see cref="Data.Key"/>, and the options below aren't read. On an <see cref="ExternalRecord"/>
/// (a table Gears.Data doesn't own) it marks the table's own key columns, typed as they're
/// stored (<see cref="int"/>, <see cref="long"/>, <see cref="Guid"/>, <see cref="string"/>):
/// several make a composite key, in <see cref="Order"/>.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public class KeyAttribute : Attribute
{
    /// <summary>
    /// The property's place in a composite key, lowest first; properties with the same order
    /// keep their declaration order. Ignored for a key over one property.
    /// </summary>
    public int Order { get; set; }

    /// <summary>How a new record's key value is made. <see cref="KeyGeneration.Default"/> follows EF's conventions.</summary>
    public KeyGeneration Generated { get; set; }
}

/// <summary>
/// <see cref="KeyAttribute"/> under a name of its own, for code outside the <c>Gears.Data</c>
/// namespace that also imports <c>System.ComponentModel.DataAnnotations</c>, where <c>[Key]</c> is
/// ambiguous (generated records, which use <c>[Required]</c> and <c>[Display]</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class DbKeyAttribute : KeyAttribute
{
}

/// <summary>How a new record's key value is made, for an <see cref="ExternalRecord"/>'s key.</summary>
public enum KeyGeneration
{
    /// <summary>
    /// EF's conventions: a single whole-number key is the database's (an identity or
    /// auto-increment column), a single <see cref="Guid"/> key is made by EF, and text and
    /// composite keys are given by the application.
    /// </summary>
    Default,

    /// <summary>The database makes it (an identity, a sequence or a default) and it's read back after the insert.</summary>
    Database,

    /// <summary>The application gives it: the record is inserted with the value it has.</summary>
    None
}
