namespace Gears.Code;

/// <summary>
/// Base for exceptions thrown by Gears.Framework.
/// </summary>
public class CodeException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CodeException"/> class.</summary>
    public CodeException(string message) : base(message) { }

    /// <summary>Initializes a new instance of the <see cref="CodeException"/> class.</summary>
    public CodeException(string message, Exception? innerException) : base(message, innerException) { }
}

/// <summary>
/// The spec can't be turned into code: an invalid type name, literal, expression or combination
/// of settings. <see cref="SpecValidator"/> reports the same problems as diagnostics, with the
/// same <see cref="Id"/>, so check a spec with it before generating.
/// </summary>
public class CodeSpecException : CodeException
{
    /// <summary>Initializes a new instance with <see cref="CodeDiagnosticIds.General"/>.</summary>
    public CodeSpecException(string message) : this(CodeDiagnosticIds.General, message) { }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="id">The diagnostic code, from <see cref="CodeDiagnosticIds"/>.</param>
    /// <param name="message">What is wrong.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public CodeSpecException(string id, string message, Exception? innerException = null) : base(message, innerException)
        => Id = id;

    /// <summary>The diagnostic code, from <see cref="CodeDiagnosticIds"/>.</summary>
    public string Id { get; }
}
