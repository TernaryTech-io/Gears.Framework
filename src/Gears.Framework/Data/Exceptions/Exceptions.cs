using System.Runtime.CompilerServices;

namespace Gears.Data;


public class InvalidTypeException : TernaryDataException
{
    public InvalidTypeException(Type typeToCheck, Type interfaceType)
        : base($"The type {typeToCheck.Name} is not valid for use in this context. The expected type should be assignable to the type {interfaceType.Name}")
    { }
    public static void ThrowIfNotValid(Type typeToCheck, Type interfaceType)
    {
        if (!typeToCheck.IsAssignableTo(interfaceType))
            throw new InvalidTypeException(typeToCheck, interfaceType);
    }
    public static void ThrowIfNotValid<TCheck, TInterface>()
        => ThrowIfNotValid(typeof(TCheck), typeof(TInterface));
    public static void ThrowIfNotValid<TInterface>(Type typeToCheck)
        => ThrowIfNotValid(typeToCheck, typeof(TInterface));
}

/// <summary>
/// Thrown when a data source builder for <typeparamref name="TData"/> fails.
/// </summary>
/// <typeparam name="TData">The data source type being built.</typeparam>
public class DataSourceBuilderException<TData> : DataSourceBuilderException
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public DataSourceBuilderException(string message) : base(typeof(TData), message)
    {
        
    }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public DataSourceBuilderException(string message, Exception? innerException)
        : base(typeof(TData), message, innerException)
    {
    }

    /// <summary>Initializes a new instance with a default message.</summary>
    public DataSourceBuilderException() : base(typeof(TData))
    {
    }
}

/// <summary>
/// Thrown when a data source builder fails. The message is prefixed with the data source type.
/// </summary>
public class DataSourceBuilderException : TernaryDataException
{
    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="dataSourceType">The data source type being built.</param>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public DataSourceBuilderException(Type dataSourceType, string message, Exception? innerException)
        : base($"({dataSourceType.Name}){typeof(DataSourceBuilderException<>)}: {message}", innerException)
    {
    }

    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="dataSourceType">The data source type being built.</param>
    /// <param name="message">The error message.</param>
    public DataSourceBuilderException(Type dataSourceType, string message)
        : base($"({dataSourceType.Name}){typeof(DataSourceBuilderException<>)}: {message}")
    {
    }

    /// <summary>Initializes a new instance with a default message.</summary>
    /// <param name="dataSourceType">The data source type being built.</param>
    public DataSourceBuilderException(Type dataSourceType)
        : base($"({dataSourceType.Name}){typeof(DataSourceBuilderException<>)}: Experienced an exception.")
    {
    }
}

/// <summary>
/// Provides a type-based read-only check for data source <typeparamref name="TData"/>.
/// </summary>
/// <typeparam name="TData">The data source type to check.</typeparam>
public class ReadOnlyDataSourceException<TData> : ReadOnlyDataSourceException
    where TData : class, IDataSource
{
    /// <summary>
    /// Throws if <typeparamref name="TData"/> carries a <see cref="ReadOnlyAccessAttribute"/>.
    /// </summary>
    /// <param name="caller">The calling member, filled in by the compiler.</param>
    /// <exception cref="ReadOnlyDataSourceException">The data source is read-only.</exception>
    public static void ThrowIfReadOnly([CallerMemberName] string caller = "")
    {
        if (typeof(TData).IsReadOnlyDataSource())
            throw new ReadOnlyDataSourceException($"The data source '{typeof(TData).Name}' is marked readonly and cannot perform the function '{caller}'.");
    }
}

/// <summary>
/// Thrown when a write operation is attempted against a read-only data source.
/// </summary>
public class ReadOnlyDataSourceException : TernaryDataException
{
    /// <summary>Initializes a new instance with a default message.</summary>
    public ReadOnlyDataSourceException() { }

    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public ReadOnlyDataSourceException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public ReadOnlyDataSourceException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>
    /// Throws if <paramref name="dataSource"/> is read-only.
    /// </summary>
    /// <param name="dataSource">The data source to check.</param>
    /// <param name="caller">The calling member, filled in by the compiler.</param>
    /// <exception cref="ReadOnlyDataSourceException">The data source is read-only.</exception>
    public static void ThrowIfReadOnly(IDataSource dataSource, [CallerMemberName] string caller = "")
    {
        if (dataSource.ReadOnly)
            throw new ReadOnlyDataSourceException($"The data source '{dataSource.GetType().Name}' is marked readonly and cannot perform the function '{caller}'.");
    }
}

/// <summary>
/// Thrown when a record with the requested key does not exist.
/// </summary>
public class RecordNotFoundException : TernaryDataException
{
    /// <summary>Initializes a new instance for a missing record.</summary>
    /// <param name="recordType">The type of the record that was requested.</param>
    /// <param name="id">The key that was requested.</param>
    public RecordNotFoundException(Type recordType, IKey id)
        : base($"Could not locate entity type {recordType.Name} with Id: {id}")
    {
        RecordType = recordType;
        Id = id;
    }

    /// <summary>The type of the record that was requested.</summary>
    public Type RecordType { get; }

    /// <summary>The key that was requested.</summary>
    public IKey Id { get; }
}

/// <summary>
/// Thrown when a file store can't find, read or verify a stored file (missing content, a
/// length or hash mismatch, or no content stream to upload).
/// </summary>
public class FileStorageException : TernaryDataException
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public FileStorageException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public FileStorageException(string message, Exception? innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a file's content can't be read because its storage no longer has it: the file is
/// <see cref="StorageStatus.Missing"/> (a scan didn't find it). An API answers 410 Gone.
/// </summary>
public class FileMissingException : FileStorageException
{
    /// <summary>Initializes a new instance with a message and the storage's own error.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The storage's error, when there was one.</param>
    public FileMissingException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a storage provider is asked for something it can't do: an operation whose
/// <see cref="StorageCapabilities"/> flag it doesn't have.
/// </summary>
public class StorageNotSupportedException : FileStorageException
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public StorageNotSupportedException(string message) : base(message)
    {
    }
}

/// <summary>Why a file rule refused a change: what an API answers with.</summary>
public enum FileRuleRefusal
{
    /// <summary>Not allowed (a read-only storage, a permission): 403.</summary>
    Forbidden = 403,

    /// <summary>Not now, because of the file's state (a hold, a folder that isn't empty): 409.</summary>
    Conflict = 409
}

/// <summary>Thrown when the file catalog's rules (<see cref="IFileRules"/>) refuse a change before it's made.</summary>
public class FileRuleException : FileStorageException
{
    /// <summary>Initializes a new instance.</summary>
    /// <param name="message">Why, for people.</param>
    /// <param name="refusal">The kind of refusal.</param>
    public FileRuleException(string message, FileRuleRefusal refusal = FileRuleRefusal.Forbidden) : base(message)
    {
        Refusal = refusal;
    }

    /// <summary>The kind of refusal, whose value is the HTTP status an API answers with.</summary>
    public FileRuleRefusal Refusal { get; }
}

/// <summary>
/// Thrown when a type is missing an attribute Gears.Data requires on it.
/// </summary>
public class AttributeNotAppliedException : TernaryDataException
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="typeofAttribute">The attribute type that is missing.</param>
    public AttributeNotAppliedException(string message, Type? typeofAttribute = null)
        : base(message + $"{Environment.NewLine}Type of Attribute: {typeofAttribute?.Name ?? "undefined"}")
    {
    }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    /// <param name="typeofAttribute">The attribute type that is missing.</param>
    public AttributeNotAppliedException(string message, Exception? innerException, Type? typeofAttribute = null)
        : base(message + $"{Environment.NewLine}Type of Attribute: {typeofAttribute?.Name ?? "undefined"}", innerException)
    {
    }

    /// <summary>Initializes a new instance with a default message.</summary>
    public AttributeNotAppliedException() { }
}

/// <summary>
/// Thrown when data source settings fail validation (see <see cref="DataSourceSettings.Validate"/>).
/// </summary>
public class TernaryDataSettingsException : TernaryDataException
{
    /// <summary>
    /// Initializes a new instance from validation results; the message lists every error.
    /// </summary>
    /// <param name="name">The data source the settings belong to.</param>
    /// <param name="results">The validation results.</param>
    public TernaryDataSettingsException(string name, IReadOnlyList<SettingsValidationResult> results)
        : base($"The settings for data source '{name}' are invalid:{Environment.NewLine}  "
            + string.Join($"{Environment.NewLine}  ", results.Where(r => r.Severity == SettingsSeverity.Error)))
    {
        Results = results;
    }

    /// <summary>All validation results, including warnings.</summary>
    public IReadOnlyList<SettingsValidationResult> Results { get; }
}

/// <summary>
/// The base class for exceptions thrown by Gears.Data.
/// </summary>
public abstract class TernaryDataException : Exception
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public TernaryDataException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public TernaryDataException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance with a default message.</summary>
    public TernaryDataException() { }
}
