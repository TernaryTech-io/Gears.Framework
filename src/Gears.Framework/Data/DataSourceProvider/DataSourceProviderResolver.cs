using System.Collections.Concurrent;
using Gears.Data;
using Gears.Data.Conversion.Extensions;

namespace Gears.Data;

/// <summary>
/// Looks up the registered <see cref="DataSourceConfiguration"/> for a record interface, given
/// a record, data source, provider, type or type name.
/// </summary>
public class DataSourceProviderResolver : IDataSourceProviderResolver
{
    private readonly Dictionary<Type, DataSourceConfiguration> _registeredConfiguration;
    private readonly ConcurrentDictionary<Type, List<Type>> _recordTypes = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceProviderResolver"/> class.
    /// </summary>
    /// <param name="registeredConfiguration">The registered configurations, keyed by record interface.</param>
    public DataSourceProviderResolver(Dictionary<Type, DataSourceConfiguration> registeredConfiguration)
    {
        _registeredConfiguration = registeredConfiguration;
    }

    /// <inheritdoc/>
    public Dictionary<Type, DataSourceConfiguration> RegisteredConfiguration => _registeredConfiguration;

    /// <inheritdoc/>
    public DataSourceConfiguration? GetDynamicConfig<T>()
        => GetDynamicConfig(typeof(T));

    /// <inheritdoc/>
    public DataSourceConfiguration? GetDynamicConfig(object obj)
    {
        var type = ResolveInterfaceType(obj);
        if (type == null)
            return null;
        return RegisteredConfiguration.TryGetValue(type, out var config) ? config : null;
    }

    /// <inheritdoc/>
    public DataSourceConfiguration? GetDynamicConfig<TInterface>(string name, out Type? type)
        => GetDynamicConfig(typeof(TInterface), name, out type);
    public DataSourceConfiguration? GetDynamicConfig(Type interfaceType, string name, out Type? type)
    {
        type = null;
        if (interfaceType.IsAssignableTo(typeof(IDataSource)))
        {
            var config = FindByTypeName(c => c.DataSourceType, name);
            type = config?.DataSourceType;
            return config;
        }
        if (interfaceType.IsAssignableTo(typeof(IDataSourceProvider)))
        {
            var config = FindByTypeName(c => c.ServiceType, name);
            type = config?.DataSourceType;
            return config;
        }
        if (interfaceType.IsAssignableTo(typeof(IRecord)))
        {
            type = ResolveInterfaceType(name);
            if (type != null && RegisteredConfiguration.TryGetValue(type, out var config))
                return config;
        }
        return null;
    }
    /// <summary>
    /// Finds the first registered configuration whose selected type's name matches
    /// <paramref name="name"/> (sanitized, case-insensitive).
    /// </summary>
    private DataSourceConfiguration? FindByTypeName(Func<DataSourceConfiguration, Type> selector, string name)
    {
        var sanitized = name.Sanitize();
        foreach (var config in RegisteredConfiguration.Values)
        {
            if (selector(config).Name.Equals(sanitized, StringComparison.OrdinalIgnoreCase))
                return config;
        }
        return null;
    }

    /// <summary>
    /// Resolves the registered record interface for a data source/provider (from its base
    /// type's generic arguments), a record, a type, or a type name.
    /// </summary>
    private Type? ResolveInterfaceType(object obj)
    {
        if (obj == null)
            return null;
        if (obj is IDataSourceProvider || obj is IDataSource)
            return obj.GetType().RecordInterfaceType();
        if (obj is IRecord)
            return GetInterface(obj.GetType());
        if (obj is Type t)
            return GetInterface(t);
        if (obj is string s)
        {
            var type = Type.GetType(s.Sanitize(), false, true);
            if (type != null)
                return GetInterface(type);
        }
        return null;

        Type? GetInterface(Type type)
            => type.GetInterfaces().FirstOrDefault(RegisteredConfiguration.ContainsKey);
    }

    /// <inheritdoc/>
    public DataSourceConfiguration? GetConfigForRecord(string interfaceName, string typeName, out Type? type)
    {
        type = null;
        foreach (var config in RegisteredConfiguration.Values)
        {
            var recordInterface = config.DataSourceType.RecordInterfaceType();
            if (recordInterface == null || !NameMatches(recordInterface, interfaceName))
                continue;
            var recordTypes = _recordTypes.GetOrAdd(recordInterface, i => i.GetRecordTypesForInterface());
            type = recordTypes.FirstOrDefault(t => NameMatches(t, typeName));
            return type == null ? null : config;
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="name"/> names <paramref name="type"/>: its full name, or its short
    /// name compared case-insensitively ignoring '-' and '_' (so <c>order-line</c> matches <c>OrderLine</c>).
    /// </summary>
    private static bool NameMatches(Type type, string name)
        => string.Equals(type.FullName, name, StringComparison.Ordinal)
        || string.Equals(StripSeparators(type.Name), StripSeparators(name), StringComparison.OrdinalIgnoreCase);

    private static string StripSeparators(string name)
        => name.Replace("-", string.Empty).Replace("_", string.Empty);
}

/// <summary>
/// Looks up the registered <see cref="DataSourceConfiguration"/> for a record interface.
/// </summary>
public interface IDataSourceProviderResolver
{
    /// <summary>The registered configurations, keyed by record interface.</summary>
    Dictionary<Type, DataSourceConfiguration> RegisteredConfiguration { get; }

    /// <summary>Gets the configuration for the record interface implemented by <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">A record type implementing a registered record interface.</typeparam>
    /// <returns>The configuration, or <see langword="null"/> if none is registered.</returns>
    DataSourceConfiguration? GetDynamicConfig<T>();

    /// <summary>
    /// Gets the configuration for the record interface associated with <paramref name="obj"/>:
    /// a data source, provider, record, <see cref="Type"/> or type name.
    /// </summary>
    /// <param name="obj">The object to resolve.</param>
    /// <returns>The configuration, or <see langword="null"/> if none is registered.</returns>
    DataSourceConfiguration? GetDynamicConfig(object obj);

    /// <summary>
    /// Gets a configuration by name. When <typeparamref name="TInterface"/> is a data source or
    /// provider type, <paramref name="name"/> is matched (case-insensitively) against the
    /// registered data source or service type names; when it is a record type,
    /// <paramref name="name"/> is resolved as a type name.
    /// </summary>
    /// <typeparam name="TInterface">The kind of type <paramref name="name"/> names.</typeparam>
    /// <param name="name">The type name to look up.</param>
    /// <param name="type">The resolved type, or <see langword="null"/>.</param>
    /// <returns>The configuration, or <see langword="null"/> if none matched.</returns>
    DataSourceConfiguration? GetDynamicConfig<TInterface>(string typeName, out Type? type);
    DataSourceConfiguration? GetDynamicConfig(Type interfaceType, string typeName, out Type? type);

    /// <summary>
    /// Gets the configuration for a record interface and the concrete record type within it, both
    /// by name. Names match a type's full name, or its short name case-insensitively ignoring '-'
    /// and '_' (so <c>IOrderRecord</c> / <c>order-line</c> match <c>IOrderRecord</c> / <c>OrderLine</c>).
    /// </summary>
    /// <param name="interfaceName">The record interface's name.</param>
    /// <param name="typeName">The concrete record type's name.</param>
    /// <param name="type">The concrete record type, or <see langword="null"/> if either name didn't match.</param>
    /// <returns>The configuration, or <see langword="null"/> if either name didn't match.</returns>
    DataSourceConfiguration? GetConfigForRecord(string interfaceName, string typeName, out Type? type);
}
