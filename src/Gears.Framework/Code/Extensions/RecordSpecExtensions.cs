using Gears.Code;

namespace Gears.Data.Code;

/// <summary>
/// Builds a data model library on a code spec: categories (record interfaces
/// deriving from <see cref="IRecord"/>) and records (<see cref="RecordBase"/> classes that
/// implement one).
/// </summary>
public static class RecordSpecExtensions
{
    /// <summary>
    /// Makes <paramref name="assembly"/> a Gears.Data model library: it references
    /// Gears.Data and Gears.Data.Conversion (<c>DataTypeFormat</c>), and properties whose
    /// source name differs from their identifier get <c>[DbColumn("source name")]</c>.
    /// </summary>
    public static CodeAssembly AsRecordLibrary(this CodeAssembly assembly)
    {
        assembly.SourceNameAttribute = CodeTypeRef.From<DbColumnAttribute>();
        assembly.AddReferenceOnce(CodeReference.ToAssemblyOf(typeof(IRecord)));
        assembly.AddReferenceOnce(CodeReference.ToAssemblyOf(typeof(Types.DataTypeFormat)));
        return assembly;
    }

    /// <summary>
    /// The record interface name for a category: <c>I</c> plus the PascalCase name, so
    /// "Online Shop" becomes <c>IOnlineShop</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The name has no letters or digits.</exception>
    public static string CategoryInterfaceName(string category)
    {
        if (!IdentifierRules.TryToPascalCase(category, out var pascal))
            throw new ArgumentException($"'{category}' can't be made into an identifier.", nameof(category));
        pascal = pascal.TrimStart('@', '_');
        return pascal.Length > 1 && pascal[0] == 'I' && char.IsUpper(pascal[1]) ? pascal : $"I{pascal}";
    }

    /// <summary>
    /// The category name a record interface stands for: <c>IOnlineShop</c> becomes
    /// <c>OnlineShop</c>. Used to name its data source and provider.
    /// </summary>
    public static string CategoryBaseName(CodeInterface category)
        => category.Name.Length > 1 && category.Name[0] == 'I' && char.IsUpper(category.Name[1]) ? category.Name[1..] : category.Name;

    /// <summary>
    /// Adds a category: a record interface named by <see cref="CategoryInterfaceName"/> that
    /// derives from <see cref="IRecord"/>. Returns the existing one when the category is already
    /// there.
    /// </summary>
    public static CodeInterface HasCategory(this CodeAssembly assembly, string category, string? description = null)
    {
        var name = CategoryInterfaceName(category);
        var existing = assembly.Interfaces.FirstOrDefault(i => i.Name == name);
        if (existing is not null)
            return existing;
        assembly.AsRecordLibrary();
        var codeInterface = assembly.HasInterface(name).HasBaseInterface<IRecord>();
        codeInterface.Description = description;
        return codeInterface;
    }

    /// <summary>
    /// Adds a record to <paramref name="category"/>: a partial class deriving from
    /// <see cref="RecordBase"/> that implements the category's interface.
    /// </summary>
    public static CodeClass HasRecord(this CodeAssembly assembly, CodeInterface category, string name, string? description = null)
    {
        var record = assembly.HasClass(name)
            .HasBaseClass<RecordBase>()
            .HasBaseInterface(new CodeTypeRef(category.Name, category.Namespace));
        record.Description = description;
        return record;
    }

    /// <summary>
    /// Adds a record for a table Gears.Data doesn't own to <paramref name="category"/>: a
    /// partial class deriving from <see cref="ExternalRecord"/>, mapped to <paramref name="table"/>
    /// (in <paramref name="schema"/>, when given) by <c>[DbTable]</c>. Mark its key columns with
    /// <see cref="RecordPropertyExtensions.AsKey"/>; without any it's read only (a view).
    /// </summary>
    public static CodeClass HasExternalRecord(this CodeAssembly assembly, CodeInterface category, string name, string table, string? schema = null,
        string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var record = assembly.HasClass(name)
            .HasBaseClass<ExternalRecord>()
            .HasBaseInterface(new CodeTypeRef(category.Name, category.Namespace));
        record.Description = description;
        var attribute = record.HasAttribute<DbTableAttribute>().HasPositionalArgument(table);
        if (!string.IsNullOrWhiteSpace(schema))
            attribute.HasNamedArgument(nameof(DbTableAttribute.Schema), schema);
        return record;
    }

    /// <summary>The records that implement <paramref name="category"/>.</summary>
    public static IEnumerable<CodeClass> RecordsOf(this CodeAssembly assembly, CodeInterface category)
        => assembly.Classes.Where(c => c.BaseInterfaces.Any(i => i.Name == category.Name));

    internal static void AddReferenceOnce(this CodeAssembly assembly, CodeReference reference)
    {
        if (!assembly.References.Contains(reference))
            assembly.HasReference(reference);
    }
}