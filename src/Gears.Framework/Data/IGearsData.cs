using System.Reflection;

namespace Gears.Data;

/// <summary>
/// The set of types resolved for one record interface on one provider, used to register the
/// provider with dependency injection (see <see cref="DependenctInjectionExtentions.RegisterDataSourceProvider"/>).
/// </summary>
public struct DataSourceConfiguration
{
    /// <summary>The provider the configuration is for.</summary>
    public DataSourceProvider DataSourceProvider { get; set; }

    /// <summary>The concrete data source type.</summary>
    public Type DataSourceType { get; set; }

    /// <summary>The data source provider (service) type application code injects.</summary>
    public Type ServiceType { get; set; }

    /// <summary>The provider options type.</summary>
    public Type OptionsType { get; set; }

    /// <summary>The data source factory type.</summary>
    public Type FactoryType { get; set; }

    /// <summary>The data source builder type, if the provider has one.</summary>
    public Type? BuilderType { get; set; }

    /// <summary>The provider's file store type, if the provider has one.</summary>
    public Type? FileStorageType { get; set; }

    /// <summary>The builder type for <see cref="FileStorageType"/>, if the provider has both.</summary>
    public Type? FileStorageBuilder { get; set; }

    /// <summary>The provider options instance registered for <see cref="OptionsType"/>. Set by the caller.</summary>
    public IDataSourceProviderOptions ProviderOptions { get; set; }
}

/// <summary>
/// The reflection engine behind auto-configuration. Its static members discover, across the
/// loaded Gears.Data assemblies, the data source, provider, options, factory and builder types
/// for a record interface and <see cref="DataSourceProvider"/>. Also a marker interface for
/// types participating in that discovery.
/// </summary>
public interface ITernaryData
{
    /// <summary>
    /// Resolves the data source, service, options, factory and builder types for a record
    /// interface on a provider. <see cref="DataSourceConfiguration.ProviderOptions"/> is left for
    /// the caller to set.
    /// </summary>
    /// <param name="intefaceType">The record interface.</param>
    /// <param name="provider">The provider.</param>
    public static DataSourceConfiguration GetDynamicConfiguraton(Type intefaceType, DataSourceProvider provider)
    {
        var assembly = GetProviderAssembly(provider);
        var dataSourceType = GetDataSourceType(intefaceType, provider);
        var builderType = GetBuilderType(assembly, provider);
        var fileStorageType = GetFileStorageType(assembly, provider);
        return new DataSourceConfiguration()
        {
            DataSourceProvider = provider,
            OptionsType = GetOptionsType(assembly),
            FactoryType = GetProviderFactoryType(assembly),
            DataSourceType = dataSourceType,
            ServiceType = GetDataServiceType(assembly, intefaceType, provider),
            BuilderType = builderType?.MakeGenericType(dataSourceType),
            FileStorageType = fileStorageType,
            FileStorageBuilder = fileStorageType == null ? null : builderType?.MakeGenericType(fileStorageType)
        };
    }

    /// <summary>
    /// Finds, in the record interface's assembly, the data source provider (service) type for
    /// <paramref name="provider"/> whose base type (or base type's base type) takes
    /// <paramref name="recordType"/> as a generic argument.
    /// </summary>
    /// <param name="assembly">The provider assembly. Currently unused; the record interface's assembly is searched.</param>
    /// <param name="recordType">The record interface.</param>
    /// <param name="provider">The provider.</param>
    /// <exception cref="InvalidOperationException">No matching type was found.</exception>
    public static Type GetDataServiceType(Assembly assembly, Type recordType, DataSourceProvider provider)
    {
        // Our Gears Services don't have an Type variable, and the user's may not as well.
        // Need to figure out how to handle this. I like the idea of registering a generic service with a specific
        // back end Service<TData>
        return recordType.Assembly.GetTypesByInterface<IDataSourceProvider>()
            .First(t => IsProviderTypeFor(t, recordType, provider));
    }

    /// <summary>
    /// Finds, in the record interface's assembly, the data source type for
    /// <paramref name="provider"/> whose base type (or base type's base type) takes
    /// <paramref name="recordType"/> as a generic argument.
    /// </summary>
    /// <param name="recordType">The record interface.</param>
    /// <param name="provider">The provider.</param>
    /// <exception cref="InvalidOperationException">No matching type was found.</exception>
    public static Type GetDataSourceType(Type recordType, DataSourceProvider provider)
        => recordType.Assembly.GetTypesByInterface<IDataSource>()
            .First(t => IsProviderTypeFor(t, recordType, provider));

    /// <summary>
    /// Finds the first data source builder type in the provider assembly.
    /// </summary>
    /// <param name="assembly">The provider assembly.</param>
    /// <param name="provider">The provider. Currently unused.</param>
    /// <returns>The (open generic) builder type, or <see langword="null"/>.</returns>
    public static Type? GetBuilderType(Assembly assembly, DataSourceProvider provider)
        => assembly.GetTypesByInterface<IDataSourceBuilder>().FirstOrDefault();

    /// <summary>
    /// Finds the first file store type in the provider assembly.
    /// </summary>
    /// <param name="assembly">The provider assembly.</param>
    /// <param name="provider">The provider. Currently unused.</param>
    /// <returns>The (open generic) builder type, or <see langword="null"/>.</returns>
    public static Type? GetFileStorageType(Assembly assembly, DataSourceProvider provider)
        => assembly.GetTypesByInterface<IFileStore>().FirstOrDefault();

    /// <summary>
    /// Whether <paramref name="type"/> is tagged for <paramref name="provider"/> and its base type
    /// (or base type's base type) takes <paramref name="recordType"/> as a generic argument.
    /// </summary>
    private static bool IsProviderTypeFor(Type type, Type recordType, DataSourceProvider provider)
    {
        var att = type.GetCustomAttribute<DataSourceProviderAttribute>();
        if (att == null || att.ProviderType != provider)
            return false;
        return type.BaseTypeArguments().Contains(recordType)
            || (type.BaseType?.BaseTypeArguments().Contains(recordType) ?? false);
    }

    static ITernaryData Activate(string typeName, params object?[]? arguments)
        => Activate(FindType(typeName), arguments);

    static TInterface Activate<TInterface>(string typeName, params object?[]? arguments) where TInterface : class, ITernaryData
        => Activate<TInterface>(FindType<TInterface>(typeName), arguments);

    static ITernaryData Activate(Type type, params object?[]? arguments)
        => (ITernaryData?)Activator.CreateInstance(type, arguments)
            ?? throw new Exception($"Could not create a instance of '{type.Name}'");

    static TInterface Activate<TInterface>(Type type, params object?[]? arguments) where TInterface : class, ITernaryData
        => (TInterface?)Activator.CreateInstance(type, arguments)
            ?? throw new Exception($"Could not create a instance of '{type.Name}'");

    static T Activate<T>(params object?[]? arguments) where T : class, ITernaryData
        => Activate<T>(typeof(T), arguments);

    static Type FindType(string typeName) => FindType<ITernaryData>(typeName);

    static Type FindType<TInterface>(string typeName) where TInterface : ITernaryData
        => GetTypesByInterface<TInterface>().FirstOrDefault(t => t.Name == typeName || t.FullName == typeName)
            ?? throw new Exception($"Could not resolve Type {typeName}");

    /// <summary>
    /// Gets the concrete classes across the loaded Gears.Data provider assemblies that
    /// implement <typeparamref name="TInterface"/>.
    /// </summary>
    public static List<Type> GetTypesByInterface<TInterface>()
        => GetTypesByInterface(typeof(TInterface));

    /// <summary>
    /// Gets the concrete classes across the loaded Gears.Data provider assemblies that
    /// implement <paramref name="type"/>.
    /// </summary>
    /// <exception cref="Exception"><paramref name="type"/> is not an interface.</exception>
    public static List<Type> GetTypesByInterface(Type type)
    {
        if (!type.IsInterface)
            throw new Exception("The type passed to 'GetTypesByInterface' should be an interface type.");
        return GetDataTypes()
            .Where(t => type.IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
            .ToList();
    }

    /// <summary>Gets every type in the loaded Gears.Data provider assemblies.</summary>
    internal static List<Type> GetDataTypes()
        => GetDataAssemblies().SelectMany(a => a.GetTypes()).ToList();

    static Type GetOptionsType(Assembly assembly)
        => assembly.GetTypes().First(t => typeof(IDataSourceProviderOptions).IsAssignableFrom(t));

    static Type GetProviderFactoryType(Assembly assembly)
        => assembly.GetTypes().First(t => typeof(IDataSourceFactory).IsAssignableFrom(t));

    /// <summary>
    /// Loads the assembly implementing <paramref name="provider"/>.
    /// </summary>
    public static Assembly GetProviderAssembly(DataSourceProvider provider)
        => AppDomain.CurrentDomain.LoadProviderAssembly(provider);

    /// <summary>
    /// Gets the loaded Gears.Data core assembly (the one marked with <see cref="TernaryDataCoreAttribute"/>).
    /// </summary>
    /// <param name="provider">Currently unused.</param>
    public static Assembly GetCoreAssembly(DataSourceProvider provider)
        => AppDomain.CurrentDomain.GetAssemblies()
            .First(a => a.GetCustomAttribute<TernaryDataCoreAttribute>() != null);

    /// <summary>Gets the loaded assemblies marked with <see cref="TernaryDataAttribute"/>.</summary>
    internal static List<Assembly> GetDataAssemblies()
        => AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetCustomAttribute<TernaryDataAttribute>() != null).ToList();
}
