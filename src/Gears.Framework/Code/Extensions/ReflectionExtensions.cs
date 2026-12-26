using System.ComponentModel;
using System.Reflection;
using Gears.Data.Types;

namespace Gears.Code;

public static class ReflectionExtensions
{       
    public static bool IsReadOnly(this PropertyInfo memberInfo, bool inherit = false)
    {
        return !memberInfo.CanWrite
            || memberInfo.HasAttribute<ReadOnlyAttribute>();
    }    
    public static bool HasAttribute<T>(this PropertyInfo prop) where T : Attribute
    {
        return prop.GetCustomAttribute<T>() != null;
    }
    public static bool HasAttribute<T>(this MemberInfo member) where T : Attribute
    {
        return member.GetCustomAttribute<T>() != null;
    }
    public static bool HasAttribute<T>(this Type type) where T : Attribute
    {
        return type.GetCustomAttribute<T>() != null;
    }
    public static bool IsSystemType(this Type type)
    {
        return !string.IsNullOrWhiteSpace(type.FullName) && type.FullName.StartsWith("System.");
    }

    public static Type? GetValueType(this DataTypeFormat dataType)
    {
        switch (dataType)
        {
            case DataTypeFormat.String:
                return typeof(string);
            case DataTypeFormat.Binary:
                return typeof(byte[]);
            case DataTypeFormat.Date:
                return typeof(DateTime);
            case DataTypeFormat.Number:
                return typeof(long);
            case DataTypeFormat.Decimal:
                return typeof(decimal);
            case DataTypeFormat.Relation:
                return typeof(string); //is it though?
            case DataTypeFormat.Currency:
                return typeof(decimal);
            case DataTypeFormat.Array:
                return typeof(Array);
            default:
                return null;
        }
    }

    public static bool CheckValidValue(this DataTypeFormat datatype, object value)
    {
        return value.GetType() == datatype.GetValueType();
    }
}