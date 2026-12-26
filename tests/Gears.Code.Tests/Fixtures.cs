// Stand-ins for the domain types a downstream library (such as Gears.Data) provides. Gears.Code
// doesn't know about any of them: generated code references them by name, and the tests compile
// that code against this assembly.
namespace Gears.Code.Tests.Fixtures;

/// <summary>Maps a property to a column; takes the source name, like Gears.Data's DbColumn.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ColumnAttribute : Attribute
{
    public ColumnAttribute() { }
    public ColumnAttribute(string name) => Name = name;
    public ColumnAttribute(int order) => Order = order;
    public string? Name { get; }
    public int Order { get; set; } = -1;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class TableAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public string? Schema { get; set; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class IndexedAttribute : Attribute
{
    public bool Unique { get; set; }
    public long GroupId { get; set; } = -1;
}

/// <summary>The attribute the original (version 0) spec example used.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CsvColumnAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IEntity
{
    Guid Id { get; set; }
}

public abstract class EntityBase : IEntity
{
    public Guid Id { get; set; }
}

public sealed class Key
{
}

/// <summary>A base class whose only constructor takes arguments, like a Gears.Data data source.</summary>
public abstract class SourceBase(string name, int size)
{
    public string SourceName { get; } = name;
    public int Size { get; } = size;
}

public enum Relation
{
    ToOne,
    ToMany
}
