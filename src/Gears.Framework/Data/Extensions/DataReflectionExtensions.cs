using Microsoft.EntityFrameworkCore.Infrastructure;
using System.Linq.Expressions;
using System.Reflection;

namespace Gears.Data;

/// <summary>
/// Reflection helpers used to discover record types, data sources and provider assemblies.
/// </summary>
public static class ReflectionExtensions
{
    /// <summary>
    /// Creates a copy of a record without its identity: <c>Id</c>, version-token properties and
    /// members declared on <see cref="IRecord"/>/<see cref="RecordBase"/> are not copied, nor are
    /// <see langword="null"/> values.
    /// </summary>
    /// <typeparam name="TRecord">The record type.</typeparam>
    /// <param name="record">The record to copy.</param>
    /// <param name="datesToUtc">Convert <see cref="DateTime"/> values to UTC while copying.</param>
    /// <returns>The new record.</returns>
    public static TRecord Clone<TRecord>(this TRecord record, bool datesToUtc = true) where TRecord : class, IRecord
    {
        var newInstance = Activator.CreateInstance<TRecord>();
        foreach (var property in record.GetType().GetProperties())
        {
            if (!property.CanWrite) continue;
            if (property.Name == "Id") continue;
            if (property.VersionAttribute() != null) continue;
            if (property.DeclaringType == typeof(IRecord) || property.DeclaringType == typeof(RecordBase)) continue;
            var value = property.GetValue(record);
            if (value == null) continue;
            if (datesToUtc && value is DateTime dt)
                value = dt.ToUniversalTime();
            property.SetValue(newInstance, value);
        }
        return newInstance;
    }

    /// <summary>
    /// Whether the record has no key yet (its <see cref="IRecord.Id"/> is <see langword="null"/>
    /// or a null <see cref="Key"/>).
    /// </summary>
    public static bool IdIsNull(this IRecord _this)
        => _this.Id is null || _this.Id.IsNull;

    /// <summary>
    /// Gets the concrete record types in the interface's assembly that implement it.
    /// </summary>
    /// <param name="type">A record interface deriving from <see cref="IRecord"/>.</param>
    /// <exception cref="InvalidOperationException"><paramref name="type"/> does not derive from <see cref="IRecord"/>.</exception>
    public static List<Type> GetRecordTypesForInterface(this Type type)
    {
        if (!type.IsAssignableTo(typeof(IRecord)))
            throw new InvalidOperationException("This method is reserved for types that derive from the IRecord interface");
        return type.Assembly.GetTypesByInterface(type);
    }

    /// <summary>
    /// Gets the schema named by the record type's <see cref="DbTableAttribute"/>, if any. Use
    /// <see cref="DatabaseSettings.ResolveSchema"/> to apply the configured and provider defaults.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="type"/> does not derive from <see cref="IRecord"/>.</exception>
    public static string? GetSchema(this Type type)
    {
        if (!type.IsAssignableTo(typeof(IRecord)))
            throw new InvalidOperationException("This method is reserved for types that derive from the IRecord interface");
        return type.GetCustomAttribute<DbTableAttribute>()?.Schema;
    }

    /// <summary>
    /// Gets the concrete (non-abstract) classes in the assembly assignable to <typeparamref name="TInterface"/>.
    /// </summary>
    public static List<Type> GetTypesByInterface<TInterface>(this Assembly _this)
        => _this.GetTypesByInterface(typeof(TInterface));

    /// <summary>
    /// Gets the concrete (non-abstract) classes in the assembly assignable to <paramref name="interfaceType"/>.
    /// </summary>
    public static List<Type> GetTypesByInterface(this Assembly _this, Type interfaceType)
        => _this.GetTypes()
            .Where(t => interfaceType.IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
            .ToList();

    /// <summary>
    /// Loads the assembly implementing <paramref name="provider"/> from the app's base directory,
    /// using the name declared by the provider's <see cref="GearsDataAssemblyAttribute"/>.
    /// </summary>
    /// <exception cref="Exception">The provider declares no assembly, or the assembly file isn't present.</exception>
    public static Assembly LoadProviderAssembly(this AppDomain domain, DataSourceProvider provider)
    {
        var assemblyName = provider.GetDataAssemblyType()
            ?? throw new Exception("The provider assembly attribute is blank.");
        var file = new DirectoryInfo(domain.BaseDirectory)
            .GetFiles("*.dll")
            .FirstOrDefault(f => f.Extension == ".dll" && f.Name.StartsWith(assemblyName))
            ?? throw new Exception("The provider assembly is not present.");
        return Assembly.LoadFrom(file.FullName);
    }

    /// <summary>
    /// Gets the assembly name declared by the provider's <see cref="GearsDataAssemblyAttribute"/>, if any.
    /// </summary>
    internal static string? GetDataAssemblyType(this DataSourceProvider _this)
        => _this.GetType()
            .GetField(_this.ToString())?
            .GetCustomAttribute<GearsDataAssemblyAttribute>()?
            .AssemblyName;

    /// <summary>
    /// Whether the type is a data source marked with <see cref="ReadOnlyAccessAttribute"/>.
    /// </summary>
    public static bool IsReadOnlyDataSource(this Type _this)
        => _this.IsAssignableTo(typeof(IDataSource))
            && _this.GetCustomAttribute<ReadOnlyAccessAttribute>() != null;

    /// <summary>
    /// Gets the record interface a data source, provider or builder serves: the first generic
    /// argument of its base type that derives from <see cref="IRecord"/>.
    /// </summary>
    /// <returns>The record interface, or <see langword="null"/> if none is found.</returns>
    public static Type? RecordInterfaceType(this Type _this)
        => _this.BaseTypeArguments().FirstOrDefault(t => t.IsAssignableTo(typeof(IRecord)));

    /// <summary>
    /// Gets the provider declared by the type's <see cref="DataSourceProviderAttribute"/>, if any.
    /// </summary>
    public static DataSourceProvider? DataSourceProviderType(this Type _this)
        => _this.GetCustomAttribute<DataSourceProviderAttribute>()?.ProviderType;

    /// <summary>
    /// Gets the generic type arguments of the type's base type, or an empty array.
    /// </summary>
    public static Type[] BaseTypeArguments(this Type _this)
        => _this.BaseType?.GenericTypeArguments ?? [];

    /// <summary>
    /// Closes the first generic method named <paramref name="methodName"/> on <typeparamref name="T"/>
    /// over <paramref name="genericArgument"/>.
    /// </summary>
    internal static MethodInfo MakeGenericMethod<T>(this IInfrastructure<T> _this, Type genericArgument, string methodName, BindingFlags? bindingFlags = null)
    {
        var methods = bindingFlags.HasValue
            ? typeof(T).GetMethods(bindingFlags.Value)
            : typeof(T).GetMethods();
        var method = methods.First(m => m.Name == methodName && m.IsGenericMethodDefinition);
        return method.MakeGenericMethod(genericArgument);
    }

    /// <summary>
    /// Closes the first generic method named <paramref name="methodName"/> on
    /// <see cref="IDataSource{TRecord, TKey}"/> over <paramref name="typeArgument"/>.
    /// </summary>
    /// <exception cref="Exception">No such method exists.</exception>
    internal static MethodInfo MakeGenericMethod<TRecord, TKey>(this IDataSource<TRecord, TKey> _this, Type typeArgument, string methodName, BindingFlags? bindingFlags = null)
        where TRecord : IRecord
        where TKey : class, IKey
    {
        var source = typeof(IDataSource<TRecord, TKey>);
        var methods = bindingFlags.HasValue
            ? source.GetMethods(bindingFlags.Value)
            : source.GetMethods();
        var method = methods.FirstOrDefault(m => m.Name == methodName && m.IsGenericMethodDefinition)
            ?? throw new Exception($"Could not locate method {methodName}");
        return method.MakeGenericMethod(typeArgument);
    }

    /// <summary>
    /// Builds a <c>x =&gt; x.Property</c> lambda over <paramref name="type"/>.
    /// </summary>
    internal static LambdaExpression BuildMemberLambda<T>(this IInfrastructure<T> _this, Type type, PropertyInfo prop)
    {
        var param = Expression.Parameter(type, "x");
        var propertyAccess = Expression.Property(param, prop);
        var delegateType = typeof(Func<,>).MakeGenericType(type, prop.PropertyType);
        return Expression.Lambda(delegateType, propertyAccess, param);
    }

    /// <summary>
    /// Naively pluralizes an English word: adds "es" after s, x, z, ch or sh, otherwise "s".
    /// </summary>
    public static string PluralizeSimple(this string word)
    {
        if (word.EndsWith('s') || word.EndsWith('x') || word.EndsWith('z') ||
            word.EndsWith("ch") || word.EndsWith("sh"))
            return word + "es";
        return word + "s";
    }
}
