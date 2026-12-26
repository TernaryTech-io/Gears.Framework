using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gears.Data.Conversion.Extensions;

internal static class ConverterExtensions
{                
    internal static Func<object?, object?> SanitizeConverter<TIn, TOut>(this
            Func<TIn, TOut> convertFunc,
            bool convertsNulls)
            => convertsNulls
                ? v => convertFunc((TIn)v!)
                : v => v == null
                    ? null
                    : convertFunc(v.Sanitize<TIn>());

    public static DataTypeConverter ToGenericType(this DataTypeConverter _this)
    {
        return (DataTypeConverter)Activator.CreateInstance(
                        typeof(DataTypeConverter<,>).MakeGenericType(
                            _this.ModelType,
                            _this.ProviderType))!;
    }
}
