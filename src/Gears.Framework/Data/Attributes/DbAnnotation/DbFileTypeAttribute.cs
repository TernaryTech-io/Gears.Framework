namespace Gears.Data;

/// <summary>
/// Marks a record type as a <b>file type</b> (File-Storage-Plan S5): its records describe files in
/// the catalog, one per file, each keyed by the file's catalog id (a Contract with its
/// Counterparty and Signed on). A file names its type in <see cref="FileRecord.FileType"/>, by the
/// class's name. A file with no type is Unclassified.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class DbFileTypeAttribute : Attribute
{
    /// <summary>The name a file with no file type has.</summary>
    public const string Unclassified = "Unclassified";
}
