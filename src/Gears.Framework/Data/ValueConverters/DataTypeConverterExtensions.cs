using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Gears.Data.Conversion;

namespace Gears.Data;

public static class DataTypeConverterExtensions
{
    public static ValueConverter<TModel, TProvider> ToValueConverter<TModel, TProvider>(this DataTypeConverter<TModel, TProvider> _this, 
        ConverterMappingHints? hints = null)
        => new ValueConverter<TModel, TProvider>(_this.ConvertToProviderExpression, _this.ConvertFromProviderExpression, hints);
    public static ValueConverter ToValueConverter(this DataTypeConverter _this, ConverterMappingHints? hints = null)
    {
        var genericType = typeof(ValueConverter<,>).MakeGenericType([_this.ModelType, _this.ProviderType]);
        return (ValueConverter)Activator.CreateInstance(genericType, [_this.ConvertToProviderExpression, _this.ConvertFromProviderExpression, hints])!;
    }
    public static ValueConverter ToValueConverter(this DbHasConversionAttribute _this, ConverterMappingHints? hints = null)
    {
        var convert = (DataTypeConverter)Activator.CreateInstance(_this.ConverterType)!;
        return convert.ToValueConverter(hints);        
    }
    public static DataTypeConverter? ToDataTypeConverter(this DbHasConversionAttribute _this, ConverterMappingHints? hints = null)
    {
        if (_this.ConverterType != null)
            return (DataTypeConverter)Activator.CreateInstance(_this.ConverterType)!;
        else
            return null;
    }
}
