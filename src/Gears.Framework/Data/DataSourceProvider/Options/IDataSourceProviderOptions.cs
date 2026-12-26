namespace Gears.Data;

/// <summary>
/// Strongly-typed provider options: settings plus the action that applies them to the
/// provider's options object.
/// </summary>
/// <typeparam name="TSettings">The provider's settings type.</typeparam>
/// <typeparam name="TOptions">The provider's options object the settings are applied to.</typeparam>
public interface IDataSourceProviderOptions<TSettings, TOptions> : IDataSourceProviderOptions
    where TSettings : DataSourceSettings
    where TOptions : notnull
{
    /// <summary>Applies the settings to the provider's options object.</summary>
    new Action<TSettings, TOptions> OptionsAction { get; set; }

    Delegate IDataSourceProviderOptions.OptionsAction
    {
        get => OptionsAction;
        set => OptionsAction = (Action<TSettings, TOptions>)value;
    }
}

/// <summary>
/// Provider options: settings plus the action that applies them to the provider's options object.
/// </summary>
public interface IDataSourceProviderOptions : ITernaryData
{
    /// <summary>Applies the settings to the provider's options object. Invoked dynamically by the factory.</summary>
    Delegate OptionsAction { get; set; }

    /// <summary>The data source's settings.</summary>
    DataSourceSettings Settings { get; set; }
}
