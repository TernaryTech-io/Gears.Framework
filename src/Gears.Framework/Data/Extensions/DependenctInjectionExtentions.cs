using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gears.Data;

/// <summary>
/// Dependency injection registration for data source providers. Provider packages expose these
/// through their own <c>UseXDataSource</c> extensions; the helpers here hold the shared logic.
/// </summary>
public static class DependenctInjectionExtentions
{
    /// <summary>
    /// Registers the types described by <paramref name="config"/>: the provider options, service
    /// and factory as singletons, the builder (if any) as transient, and the data source as
    /// scoped, created through the factory. The configuration itself is registered as a singleton
    /// so a <see cref="Gears.Data.IDataSourceProviderResolver"/> can be built from every
    /// registered data source. The options are also registered under the record interface, so
    /// several interfaces on one provider keep their own settings; the provider's unkeyed options
    /// (a file store's) are the first registered.
    /// </summary>
    /// <param name="_this">The service collection.</param>
    /// <param name="config">The resolved configuration to register.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection RegisterDataSourceProvider(this IServiceCollection _this, DataSourceConfiguration config)
    {
        _this.AddSingleton(typeof(DataSourceConfiguration), config);
        _this.TryAdd(ServiceDescriptor.Singleton(config.OptionsType, config.ProviderOptions));
        if (config.ProviderOptions is { } options && config.DataSourceType.RecordInterfaceType() is { } recordInterface)
            _this.AddKeyedSingleton<IDataSourceProviderOptions>(recordInterface, options);
        _this.AddSingleton(config.ServiceType);
        _this.AddSingleton(config.FactoryType);
        if (config.BuilderType != null)
            _this.AddTransient(config.BuilderType);
        if (config.FileStorageBuilder != null)
            _this.AddTransient(config.FileStorageBuilder);
        _this.AddScoped(config.DataSourceType, sp =>
        {
            var factory = (IDataSourceFactory)sp.GetRequiredService(config.FactoryType);
            return factory.OpenDataSource(config.DataSourceType);
        });
        if (config.FileStorageType is { } fileStorageType)
        {
            _this.AddScoped(fileStorageType, sp =>
            {
                var factory = (IDataSourceFactory)sp.GetRequiredService(config.FactoryType);
                return factory.OpenDataSource(fileStorageType);
            });
        }
        return _this;
    }

    /// <summary>
    /// Registers a data source for a record interface. Sets <see cref="DataSourceSettings.Provider"/>,
    /// validates the settings, combines the provider's defaults with the caller's configuration,
    /// registers the data source, provider, factory and builder, and registers the settings as a
    /// keyed singleton (key: the record interface type).
    /// </summary>
    /// <typeparam name="TProviderOptions">The provider's options type.</typeparam>
    /// <typeparam name="TOptions">The provider's options object (e.g. <c>DbContextOptionsBuilder</c>).</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="recordInterface">The record interface served by the data source.</param>
    /// <param name="provider">The provider being registered.</param>
    /// <param name="settings">The data source's settings.</param>
    /// <param name="applyDefaults">Applies the settings to the options object (e.g. <c>UseSqlServer</c> with timeouts).</param>
    /// <param name="configureProvider">Optional caller configuration, run after <paramref name="applyDefaults"/>.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <exception cref="TernaryDataSettingsException">The settings have validation errors.</exception>
    public static IServiceCollection AddDataSource<TProviderOptions, TOptions>(this IServiceCollection services,
        Type recordInterface, DataSourceProvider provider, DatabaseSettings settings,
        Action<DatabaseSettings, TOptions> applyDefaults, Action<DatabaseSettings, TOptions>? configureProvider)
        where TProviderOptions : DataSourceProviderOptions<DatabaseSettings, TOptions>, new()
        where TOptions : notnull
    {
        settings.Provider = provider;
        var results = settings.Validate();
        if (results.Any(r => r.Severity == SettingsSeverity.Error))
            throw new TernaryDataSettingsException(recordInterface.Name, results);

        var options = new TProviderOptions
        {
            Settings = settings,
            OptionsAction = (s, o) =>
            {
                applyDefaults(s, o);
                configureProvider?.Invoke(s, o);
            }
        };
        var config = ITernaryData.GetDynamicConfiguraton(recordInterface, provider);
        config.ProviderOptions = options;
        services.RegisterDataSourceProvider(config);
        services.AddKeyedSingleton<DatabaseSettings>(recordInterface, settings);
        return services;
    }

    /// <summary>
    /// Creates <see cref="DatabaseSettings"/> and applies <paramref name="configure"/> to them.
    /// </summary>
    public static DatabaseSettings CreateSettings(Action<DatabaseSettings> configure)
    {
        var settings = new DatabaseSettings();
        configure(settings);
        return settings;
    }

    /// <summary>
    /// Reads the named data source's settings from the <c>TernaryData:DataSources</c> configuration section.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No data source has that name.</exception>
    public static DatabaseSettings ReadSettings(IConfiguration configuration, string name)
        => TernaryDataSettings.FromConfiguration(configuration).Get(name);

    /// <summary>
    /// Binds the <c>TernaryData</c> configuration section and registers the resulting
    /// <see cref="TernaryDataSettings"/> as a singleton, so the application (or a settings UI)
    /// can read every configured data source.
    /// </summary>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddTernaryDataSettings(this IServiceCollection services, IConfiguration configuration)
        => services.AddSingleton(TernaryDataSettings.FromConfiguration(configuration));

    /// <summary>
    /// Adapts a provider configuration action that doesn't need the settings.
    /// </summary>
    public static Action<DatabaseSettings, TOptions>? Adapt<TOptions>(Action<TOptions>? configure)
        => configure == null ? null : (_, o) => configure(o);
}
