namespace Gears.Code;

/// <summary>
/// The outcome of an operation on a spec: its diagnostics, and whether any is an error.
/// </summary>
public class CodeResult
{
    /// <summary>Creates a result from diagnostics.</summary>
    public CodeResult(IEnumerable<CodeDiagnostic> diagnostics)
        => Diagnostics = diagnostics.ToList();

    /// <summary>Every diagnostic, in the order found.</summary>
    public IReadOnlyList<CodeDiagnostic> Diagnostics { get; }

    /// <summary>Whether there are no errors. Warnings and infos don't count.</summary>
    public bool Success => !Errors.Any();

    /// <summary>The error diagnostics.</summary>
    public IEnumerable<CodeDiagnostic> Errors => Diagnostics.Where(d => d.Severity == CodeDiagnosticSeverity.Error);

    /// <summary>The warning diagnostics.</summary>
    public IEnumerable<CodeDiagnostic> Warnings => Diagnostics.Where(d => d.Severity == CodeDiagnosticSeverity.Warning);

    /// <summary>Throws a <see cref="CodeSpecException"/> listing the errors, if there are any.</summary>
    /// <exception cref="CodeSpecException">The result has errors.</exception>
    public void ThrowIfFailed()
    {
        var errors = Errors.ToList();
        if (errors.Count == 0)
            return;
        var message = string.Join(Environment.NewLine, errors);
        throw new CodeSpecException(errors[0].Id, $"The spec has {errors.Count} error(s):{Environment.NewLine}{message}");
    }

    /// <inheritdoc/>
    public override string ToString()
        => Diagnostics.Count == 0 ? "No diagnostics." : string.Join(Environment.NewLine, Diagnostics);
}

/// <summary>
/// A <see cref="CodeResult"/> that carries a value, e.g. a loaded spec.
/// </summary>
/// <typeparam name="T">The value's type.</typeparam>
public sealed class CodeResult<T> : CodeResult where T : class
{
    /// <summary>Creates a result.</summary>
    /// <param name="value">The value. <see langword="null"/> when the operation failed.</param>
    /// <param name="diagnostics">The diagnostics.</param>
    public CodeResult(T? value, IEnumerable<CodeDiagnostic> diagnostics) : base(diagnostics)
        => Value = value;

    /// <summary>The value, or <see langword="null"/> when there are errors that prevented producing it.</summary>
    public T? Value { get; }

    /// <summary>The value, throwing when the result failed.</summary>
    /// <exception cref="CodeSpecException">The result has errors.</exception>
    public T GetValueOrThrow()
    {
        ThrowIfFailed();
        return Value ?? throw new CodeSpecException(CodeDiagnosticIds.General, "The operation produced no value.");
    }
}
