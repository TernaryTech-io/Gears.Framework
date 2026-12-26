namespace Gears.Data;

/// <summary>
/// Base class for connection strings that identify a file. Parses the
/// <c>key=value;key=value</c> pairs of the connection string into <see cref="ValuePairs"/>,
/// leaving it to derived classes to resolve the <see cref="File"/> they point at.
/// </summary>
public abstract class FileConnectionString : IFileConnectionString
{
    private string _connectionString;
    private readonly Dictionary<string, string> _valuePairs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="FileConnectionString"/> class and parses
    /// <paramref name="connectionString"/>.
    /// </summary>
    /// <param name="connectionString">The connection string to parse.</param>
    public FileConnectionString(string connectionString)
    {
        _connectionString = connectionString;
        ParseConnenctionString();
    }

    /// <inheritdoc/>
    public abstract FileInfo File { get; }

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> ValuePairs => _valuePairs;

    /// <inheritdoc/>
    public bool Exists => File.Exists;

    /// <inheritdoc/>
    public abstract bool IsReadOnly { get; }

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The value is null, empty or whitespace.</exception>
    public string ConnectionString
    {
        get => _connectionString;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _connectionString = value;
        }
    }

    /// <summary>
    /// Splits the connection string on <c>;</c> and adds each <c>key=value</c> part to
    /// <see cref="ValuePairs"/>, splitting on the first <c>=</c> only, so a value may contain
    /// <c>=</c> (DuckDB's <c>Data Source=:memory:?cache=shared</c>). Keys and values are trimmed;
    /// parts without <c>=</c> are skipped. Called from the constructor.
    /// </summary>
    protected virtual void ParseConnenctionString()
    {
        foreach (var part in _connectionString.Split(';'))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0)
                continue;
            _valuePairs[part[..separator].Trim()] = part[(separator + 1)..].Trim();
        }
    }
}

/// <summary>
/// A connection string identifying a file-backed data source.
/// </summary>
public interface IFileConnectionString
{
    /// <summary>The file the connection string points at.</summary>
    FileInfo File { get; }

    /// <summary>Whether <see cref="File"/> exists.</summary>
    bool Exists { get; }

    /// <summary>Whether the file should be opened read-only.</summary>
    bool IsReadOnly { get; }

    /// <summary>The raw connection string.</summary>
    string ConnectionString { get; set; }

    /// <summary>The <c>key=value</c> pairs parsed from the connection string (case-insensitive keys).</summary>
    IReadOnlyDictionary<string, string> ValuePairs { get; }
}
