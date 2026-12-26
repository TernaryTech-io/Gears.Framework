namespace Gears.Data;

/// <summary>
/// Base class pairing a data source's settings with the action that applies them to the
/// provider's options object (e.g. a <c>DbContextOptionsBuilder</c>).
/// </summary>
/// <typeparam name="TSettings">The provider's settings type.</typeparam>
/// <typeparam name="TOptions">The provider's options object the settings are applied to.</typeparam>
public abstract class DataSourceProviderOptions<TSettings, TOptions> : IDataSourceProviderOptions<TSettings, TOptions>
    where TSettings : DataSourceSettings
    where TOptions : notnull
{
    /// <inheritdoc/>
    public virtual Action<TSettings, TOptions> OptionsAction { get; set; } = (_, _) => { };

    /// <summary>The data source's settings.</summary>
    public TSettings Settings { get; set; } = null!;

    DataSourceSettings IDataSourceProviderOptions.Settings
    {
        get => Settings;
        set => Settings = (TSettings)value;
    }
}
