using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// A link from a file to a record: "this drawing belongs to Project 1042". A file can link to
/// several records and a record to several files; one (record, property, file) is linked once.
/// Written by the file catalog (<see cref="FileCatalog"/>), which keeps the file's
/// <see cref="StorageStatus.Attached"/> and <see cref="StorageStatus.Orphaned"/> in step.
/// </summary>
/// <remarks>
/// Its one index is unique over (record type, record key, property, file), in that order (the
/// order the properties are declared), so it also serves "a record's files". A file's links are
/// read without an index: a property takes one <see cref="DbIndexAttribute"/>.
/// </remarks>
[DbTable(nameof(FileLink), Schema = "storage")]
public class FileLink : RecordBase, IFileStorage
{
    /// <summary>The longest <see cref="RecordType"/>.</summary>
    public const int RecordTypeLength = 200;

    /// <summary>The longest <see cref="RecordKey"/>.</summary>
    public const int RecordKeyLength = 200;

    /// <summary>The longest <see cref="Property"/>.</summary>
    public const int PropertyLength = 100;

    /// <summary>The record's type, as the caller names it (a model's name).</summary>
    [DbIndex(GroupId = 0, Unique = true)]
    [MaxLength(RecordTypeLength)]
    public string RecordType { get; set; } = string.Empty;

    /// <summary>The record's key, as text (<see cref="Key.ToString"/>).</summary>
    [DbIndex(GroupId = 0, Unique = true)]
    [MaxLength(RecordKeyLength)]
    public string RecordKey { get; set; } = string.Empty;

    /// <summary>
    /// The record's key as a <see cref="Key"/>, when <see cref="RecordKey"/> is one (a model's
    /// record; not an external record's own key): stored as the records' ids are, so a query
    /// joins a model's records to their files on it.
    /// </summary>
    [DbIndex]
    public Key? RecordId { get; set; }

    /// <summary>The record's File or Files property the link came from; empty for a link made by hand or by a node.</summary>
    [DbIndex(GroupId = 0, Unique = true)]
    [MaxLength(PropertyLength)]
    public string Property { get; set; } = string.Empty;

    /// <summary>The linked file's <see cref="IRecord.Id"/>.</summary>
    [DbIndex(GroupId = 0, Unique = true)]
    public Key FileId { get; set; } = null!;

    /// <summary>When it was linked (UTC).</summary>
    public DateTime LinkedAt { get; set; }

    /// <summary>Who linked it: an id the caller chooses.</summary>
    public string? LinkedBy { get; set; }
}
