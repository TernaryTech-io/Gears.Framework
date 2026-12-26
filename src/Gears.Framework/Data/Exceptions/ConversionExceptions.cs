namespace Gears.Data.Conversion;

/// <summary>
/// Thrown (or recorded on <see cref="Providers.IDataTypeConversionProvider.Exception"/>) when a
/// value can't be converted.
/// </summary>
public class ConversionException : Exception
{
    /// <summary>Initializes a new instance with a message.</summary>
    /// <param name="message">The error message.</param>
    public ConversionException(string? message) : base(message) { }

    /// <summary>Initializes a new instance with a message and inner exception.</summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public ConversionException(string? message, Exception? innerException = null) : base(message, innerException) { }

    /// <summary>Initializes a new instance with a default message.</summary>
    public ConversionException() : base() { }
}
