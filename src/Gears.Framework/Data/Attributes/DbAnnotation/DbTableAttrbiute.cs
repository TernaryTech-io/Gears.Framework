namespace Gears.Data;

/// <summary>
/// Configures the collection a record type is mapped to. An alias of
/// <see cref="DbTableAttribute"/> for document-oriented data sources.
/// </summary>
public class DbCollectionAttribute : DbTableAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DbCollectionAttribute"/> class.
    /// </summary>
    /// <param name="name">The name of the collection the class is mapped to.</param>
    public DbCollectionAttribute(string name) : base(name)
    {
    }
}

/// <summary>
/// Configures the table (and optionally schema) a record type is mapped to.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class DbTableAttribute : Attribute
{
    private string _name;
    private string? _schema;

    /// <summary>
    /// Initializes a new instance of the <see cref="DbTableAttribute"/> class.
    /// </summary>
    /// <param name="name">The name of the table the class is mapped to.</param>
    public DbTableAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _name = name;
    }

    /// <summary>
    /// The name of the table the class is mapped to.
    /// </summary>
    public string Name
    {
        get => _name;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            _name = value;
        }
    }

    /// <summary>
    /// The schema of the table the class is mapped to. When not set, <see cref="DatabaseSettings.Schema"/>
    /// (or the provider default) is used. Ignored by providers without schemas.
    /// </summary>
    public string? Schema
    {
        get => _schema;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _schema = value;
        }
    }
}
