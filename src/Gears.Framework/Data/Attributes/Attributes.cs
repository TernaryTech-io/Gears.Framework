using Gears.Data;

[assembly: TernaryDataCore()]

namespace Gears.Data;

/// <summary>
/// Placed on a <see cref="DataSourceProvider"/> enum member to name the assembly that
/// implements that provider, so it can be located and loaded at runtime
/// (see <see cref="ReflectionExtensions.LoadProviderAssembly"/>).
/// </summary>
public class GearsDataAssemblyAttribute : Attribute
{
    private readonly string _providerAssembly;

    /// <summary>
    /// Initializes a new instance of the <see cref="GearsDataAssemblyAttribute"/> class.
    /// </summary>
    /// <param name="assemblyName">The name (or file-name prefix) of the provider assembly.</param>
    public GearsDataAssemblyAttribute(string assemblyName)
    {
        _providerAssembly = assemblyName;
    }

    /// <summary>
    /// The name (or file-name prefix) of the provider assembly.
    /// </summary>
    public string AssemblyName => _providerAssembly;
}

/// <summary>
/// Marks an assembly as a Gears.Data provider assembly. Assemblies carrying this attribute
/// are the ones scanned by <see cref="ITernaryData"/> when discovering data sources,
/// providers, options and factories.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public class TernaryDataAttribute : TernaryDataCoreAttribute
{
    private readonly DataSourceProvider _providerType;

    /// <summary>
    /// Initializes a new instance of the <see cref="TernaryDataAttribute"/> class.
    /// </summary>
    /// <param name="type">The provider the assembly implements.</param>
    public TernaryDataAttribute(DataSourceProvider type)
    {
        _providerType = type;
    }

    /// <summary>
    /// The provider the assembly implements.
    /// </summary>
    public DataSourceProvider ProviderType => _providerType;

    /// <inheritdoc/>
    public override DataAssemblyType Type => DataAssemblyType.Provider;
}

/// <summary>
/// Marks an assembly as the Gears.Data core assembly.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public class TernaryDataCoreAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TernaryDataCoreAttribute"/> class.
    /// </summary>
    public TernaryDataCoreAttribute()
    {
    }

    /// <summary>
    /// The role the marked assembly plays within Gears.Data.
    /// </summary>
    public virtual DataAssemblyType Type => DataAssemblyType.Core;
}

/// <summary>
/// Marks a data source class as read-only. Write operations against a data source carrying
/// this attribute throw a <see cref="ReadOnlyDataSourceException"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public class ReadOnlyAccessAttribute : Attribute
{
}

/// <summary>
/// Tags a data source, provider or builder class with the <see cref="DataSourceProvider"/>
/// it implements. Used by <see cref="ITernaryData"/> to match implementations to a provider.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class DataSourceProviderAttribute : Attribute
{
    /// <summary>
    /// The provider the class implements.
    /// </summary>
    public readonly DataSourceProvider ProviderType;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataSourceProviderAttribute"/> class.
    /// </summary>
    /// <param name="provider">The provider the class implements.</param>
    public DataSourceProviderAttribute(DataSourceProvider provider)
    {
        ProviderType = provider;
    }
}

/// <summary>
/// The role an assembly plays within Gears.Data.
/// </summary>
public enum DataAssemblyType
{
    /// <summary>The provider-agnostic core assembly.</summary>
    Core,
    /// <summary>An assembly implementing a specific <see cref="DataSourceProvider"/>.</summary>
    Provider
}
