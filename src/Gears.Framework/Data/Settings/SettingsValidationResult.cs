namespace Gears.Data;

/// <summary>
/// How serious a settings validation result is.
/// </summary>
public enum SettingsSeverity
{
    /// <summary>Informational; the settings work as given.</summary>
    Info,
    /// <summary>The settings work, but part of them will be ignored or may not do what was intended.</summary>
    Warning,
    /// <summary>The settings can't be used as given.</summary>
    Error
}

/// <summary>
/// One problem found by <see cref="DataSourceSettings.Validate"/>.
/// </summary>
/// <param name="Severity">How serious the problem is.</param>
/// <param name="Property">The settings property the problem relates to (dotted path for nested settings, e.g. <c>Protection.ProtectedSchemas</c>).</param>
/// <param name="Message">A human-readable description of the problem.</param>
public record SettingsValidationResult(SettingsSeverity Severity, string Property, string Message)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Severity}: {Property}: {Message}";
}
