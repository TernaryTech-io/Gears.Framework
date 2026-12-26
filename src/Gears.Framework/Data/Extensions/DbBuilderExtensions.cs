using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using Gears.Data.Conversion;

namespace Gears.Data;

/// <summary>
/// Reflection helpers used while building a data source's model from the <c>Db*</c> attributes.
/// </summary>
public static class DyanmicProviderExtensions
{

    /// <summary>
    /// Splits a connection string on <c>;</c> into its <c>key=value</c> pairs. Parts without
    /// exactly one <c>=</c> are skipped.
    /// </summary>
    /// <param name="source">The file data source the connection string belongs to.</param>
    /// <param name="connectionString">The connection string to parse.</param>
    /// <returns>The parsed pairs.</returns>
    public static Dictionary<string, string?> ParseConnectionString(this IDataFileSource source, string connectionString)
    {
        Dictionary<string, string?> connStringPieces = [];
        foreach (var part in connectionString.Split(';'))
        {
            if (!part.Contains('='))
                continue;
            var kvp = part.Split('=');
            if (kvp.Length == 2)
                connStringPieces.Add(kvp[0], kvp[1]);
        }
        return connStringPieces;
    }

    /// <summary>
    /// Applies <paramref name="action"/> to the model builder.
    /// </summary>
    /// <param name="_this">The model builder.</param>
    /// <param name="action">The configuration to apply.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static ModelBuilder BuildModel(this ModelBuilder _this, Action<ModelBuilder> action)
    {
        action(_this);
        return _this;
    }

    /// <summary>
    /// Gets the type's <see cref="DbTableAttribute"/> (or <see cref="DbCollectionAttribute"/>), if any.
    /// </summary>
    public static DbTableAttribute? TableAttribute(this Type _this)
        => _this.GetCustomAttribute<DbTableAttribute>();

    /// <summary>
    /// Gets the property's <see cref="DbIndexAttribute"/>.
    /// </summary>
    /// <exception cref="Exception">The property has no <see cref="DbIndexAttribute"/>.</exception>
    internal static DbIndexAttribute Index(this PropertyInfo _this)
        => _this.GetCustomAttribute<DbIndexAttribute>() ?? throw new Exception("Index Attribute cannot be null when calling this method");

    /// <summary>
    /// Whether the property is excluded from mapping, via <see cref="DbIgnoreAttribute"/> or
    /// <see cref="NotMappedAttribute"/>.
    /// </summary>
    public static bool Ignore(this PropertyInfo _this)
        => _this.IsDefined(typeof(NotMappedAttribute));

    /// <summary>
    /// Gets the property's <see cref="DbVersionAttribute"/>, if any.
    /// </summary>
    public static DbVersionAttribute? VersionAttribute(this PropertyInfo _this)
        => _this.GetCustomAttribute<DbVersionAttribute>();

    /// <summary>
    /// Finds the property on the navigation's target type whose <see cref="ForeignKeyAttribute"/>
    /// names this navigation property.
    /// </summary>
    /// <param name="_this">The navigation property.</param>
    /// <returns>The foreign-key property, or <see langword="null"/> if none is declared.</returns>
    public static PropertyInfo? GetForiegnKeyProperty(this PropertyInfo _this)
        => _this.PropertyType.GetProperties()
            .FirstOrDefault(p => p.GetCustomAttribute<ForeignKeyAttribute>()?.Name == _this.Name);

    /// <summary>
    /// Gets the element type of a generic collection type (its first generic argument).
    /// </summary>
    /// <exception cref="Exception">The type is not a generic collection or enumerable type.</exception>
    public static Type GetCollectionTypeVariable(this Type type)
    {
        if (!type.IsEnumerableOrCollection())
            throw new Exception("The type is not a collection or enumerable type");
        if (type.GetGenericArguments().Length == 0)
            throw new Exception("The type is not a collection or enumerable type");
        return type.GetGenericArguments()[0];
    }

    /// <summary>
    /// Whether the type is, or implements, <see cref="IEnumerable{T}"/> or <see cref="ICollection{T}"/>.
    /// </summary>
    public static bool IsEnumerableOrCollection(this Type _this)
        => _this.GetInterfaces().Append(_this).Any(i => i.IsGenericType &&
            (i.GetGenericTypeDefinition() == typeof(IEnumerable<>) ||
             i.GetGenericTypeDefinition() == typeof(ICollection<>)));

    /// <summary>
    /// Finds a collection property on the navigation's target type whose element type is the
    /// navigation's declaring type, i.e. the inverse side of a one-to-many relationship.
    /// </summary>
    /// <param name="_this">The navigation property.</param>
    /// <returns>The inverse navigation property, or <see langword="null"/> if none exists.</returns>
    public static PropertyInfo? TryFindNavigationProperty(this PropertyInfo _this)
        => _this.PropertyType.GetProperties().FirstOrDefault(p =>
            p.PropertyType.IsEnumerableOrCollection()
            && p.PropertyType.GetGenericArguments().Any(t => t == _this.DeclaringType));
}
