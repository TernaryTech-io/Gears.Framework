using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Gears.Data.Conversion;
using Gears.Data.Conversion.Providers;

namespace Gears.Data;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbUseConverter<T> : DbUseConverter where T : ValueConverter
{    
    public DbUseConverter() : base(typeof(T))
    {
        
    }    
}

public abstract class DbUseConverter : Attribute
{
    
    public readonly Type ValueConverterType;
    public DbUseConverter(Type converterType)
    {
        InvalidTypeException.ThrowIfNotValid<ValueConverter>(converterType);
        ValueConverterType = converterType;
    }
}

/// <summary>
/// Declares that a property's value is stored as <typeparamref name="T"/>, converted using the
/// <typeparamref name="TProvider"/> conversion provider.
/// </summary>
/// <typeparam name="T">The type the property's value is converted to for storage.</typeparam>
/// <typeparam name="TProvider">The conversion provider used to perform the conversion.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbHasConversionAttribute<T, TProvider> : DbHasConversionAttribute
    where TProvider : DataTypeConverter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DbHasConversionAttribute{T, TProvider}"/> class.
    /// </summary>
    public DbHasConversionAttribute() : base(typeof(T))
    {        
        ConverterType = typeof(TProvider);
    }
}

/// <summary>
/// Declares that a property's value is stored as <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The type the property's value is converted to for storage.</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DbHasConversionAttribute<T> : DbHasConversionAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DbHasConversionAttribute{T}"/> class.
    /// </summary>
    public DbHasConversionAttribute() : base(typeof(T))
    {
    }
}

/// <summary>
/// Base for attributes declaring how a property's value is converted for storage. Either
/// <see cref="ValueConverterType"/> (an EF Core <c>ValueConverter</c>) is used when set, or
/// the value is converted to <see cref="ConvertToType"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public abstract class DbHasConversionAttribute : Attribute
{
    private Type _type;
    private Type _converterType;

    /// <summary>
    /// Initializes a new instance of the <see cref="DbHasConversionAttribute"/> class.
    /// </summary>
    /// <param name="convertToType">The type the property's value is converted to for storage.</param>
    public DbHasConversionAttribute(Type convertToType)
    {
        _type = convertToType;
    }

    /// <summary>
    /// The type to which the property's value will be converted.
    /// </summary>
    public Type ConvertToType
    {
        get => _type;
        set => _type = value;
    }
    public Type ConverterType
    {
        get => _converterType;
        set
        {
            InvalidTypeException.ThrowIfNotValid<IDataTypeConverter>(value);
            _converterType = value;
        }
    }
}
