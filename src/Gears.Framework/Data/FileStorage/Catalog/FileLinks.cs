using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Gears.Data;

/// <summary>A data source that links its records' File properties (<see cref="FileLinks"/>): its factory says how to open its file store.</summary>
public interface IFileLinking
{
    /// <summary>Opens the file store in the data source's own database; null for none.</summary>
    Func<IFileStore>? LinksFileStore { get; set; }
}

/// <summary>
/// File properties' links (File-Storage-Plan S5 step 1): a record's string properties marked
/// <c>[DataType(DataType.Upload)]</c> name a file in the catalog (by its id, or as JSON with an
/// <c>id</c>). As a data source saves or deletes records, it works out which files each now
/// names and no longer names, and links and unlinks them in its own database's file store,
/// through the catalog, so a file is Attached while a record names it and Orphaned once none does.
/// </summary>
public static class FileLinks
{
    /// <summary>A File property's value before and after a save: the file ids it named.</summary>
    /// <param name="RecordType">The record's type name (the model's).</param>
    /// <param name="RecordKey">The record's id.</param>
    /// <param name="Property">The property.</param>
    /// <param name="Before">The file it named before; null for none (a new record).</param>
    /// <param name="After">The file it names now; null for none (a deleted record, or cleared).</param>
    public sealed record Change(string RecordType, string RecordKey, string Property, string? Before, string? After)
    {
        /// <summary>Whether it changes which file is named.</summary>
        public bool Moves => !string.Equals(Before, After, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Properties = new();

    /// <summary>A record type's File properties: readable strings marked <c>[DataType(DataType.Upload)]</c>.</summary>
    public static IReadOnlyList<PropertyInfo> PropertiesOf(Type type)
        => Properties.GetOrAdd(type, t => [.. t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string) && p.CanRead && p.GetCustomAttribute<DataTypeAttribute>()?.DataType == DataType.Upload)]);

    /// <summary>Whether records of the type have File properties.</summary>
    public static bool HasFiles(Type type) => PropertiesOf(type).Count > 0;

    /// <summary>The file a File property's value names: its JSON's <c>id</c>, or the value itself; null for none.</summary>
    public static string? FileIdOf(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text[0] != '{')
            return text;
        try
        {
            using var json = JsonDocument.Parse(text);
            foreach (var property in json.RootElement.EnumerateObject())
                if (string.Equals(property.Name, "id", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString() is { Length: > 0 } id ? id : null;
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>A record's File properties' changes: <paramref name="before"/> as it was (null when new), <paramref name="after"/> as it's saved (null when deleted).</summary>
    public static IEnumerable<Change> Of(Type type, string recordKey, Func<string, string?> before, Func<string, string?> after)
    {
        foreach (var property in PropertiesOf(type))
        {
            var change = new Change(type.Name, recordKey, property.Name, FileIdOf(before(property.Name)), FileIdOf(after(property.Name)));
            if (change.Moves)
                yield return change;
        }
    }

    /// <summary>A record's File properties' changes, from the record as it was and as it's saved.</summary>
    public static IEnumerable<Change> Of(IRecord? before, IRecord? after)
    {
        var record = after ?? before;
        if (record is null)
            return [];
        var type = record.GetType();
        return Of(type, record.Id.ToString(), name => Value(before, type, name), name => Value(after, type, name));
    }

    private static string? Value(IRecord? record, Type type, string property)
        => record is null ? null : type.GetProperty(property)?.GetValue(record) as string;

    /// <summary>
    /// Links and unlinks the changes' files in the file store <paramref name="open"/> opens. A file
    /// that isn't in the catalog (a value naming nothing, a store without the catalog's tables) is
    /// passed over with a warning: the records are saved either way.
    /// </summary>
    public static void Apply(Func<IFileStore> open, IReadOnlyCollection<Change> changes, ILogger logger)
    {
        if (changes.Count == 0)
            return;
        var catalog = new FileCatalog(open, []);
        foreach (var change in changes.Where(c => c.Moves))
        {
            if (change.Before is { } before)
                Try(() => catalog.UnlinkAsync(new Key(before), change.RecordType, change.RecordKey, change.Property).GetAwaiter().GetResult(), change, before, logger);
            if (change.After is { } after)
                Try(() => catalog.LinkAsync(new Key(after), change.RecordType, change.RecordKey, change.Property).GetAwaiter().GetResult(), change, after, logger);
        }
    }

    private static void Try(Action link, Change change, string fileId, ILogger logger)
    {
        try
        {
            link();
        }
        catch (Exception e) when (e is RecordNotFoundException or FormatException or ArgumentException)
        {
            logger.LogDebug("{Type} {Key}'s {Property} names {File}, which isn't in the catalog: it isn't linked.", change.RecordType, change.RecordKey,
                change.Property, fileId);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            logger.LogWarning(e, "{Type} {Key}'s {Property} couldn't be linked to {File}: {Reason}", change.RecordType, change.RecordKey, change.Property,
                fileId, e.GetBaseException().Message);
        }
    }
}
