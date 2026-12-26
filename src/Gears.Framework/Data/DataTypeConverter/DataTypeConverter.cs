using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gears.Data.Conversion.Extensions;

namespace Gears.Data.Conversion;

public class DataTypeConverter<TModel, TProvider> : DataTypeConverter
{
    public DataTypeConverter(Expression<Func<TModel, TProvider>> convertToProviderExpression,
        Expression<Func<TProvider, TModel>> convertFromProviderExpression) : base(convertToProviderExpression, convertFromProviderExpression)
    {
        
    }
    public override Expression<Func<TModel, TProvider>> ConvertToProviderExpression
        => (Expression<Func<TModel, TProvider>>)base.ConvertToProviderExpression;
    public override Expression<Func<TProvider, TModel>> ConvertFromProviderExpression
        => (Expression<Func<TProvider, TModel>>)base.ConvertFromProviderExpression;
    public Func<TModel, TProvider> ConvertToProviderTyped => ConvertToProviderExpression.Compile();
    public Func<TProvider, TModel> ConvertFromProviderTyped => ConvertFromProviderExpression.Compile();
    public TProvider ConvertToProvider(TModel value) => ConvertToProviderTyped(value);
    public TModel ConvertFromProvider(TProvider value) => ConvertFromProviderTyped(value);
    protected override ConstructorInfo _constructorInfo => typeof(DataTypeConverter<TModel, TProvider>).GetConstructor(
        [
            typeof(Expression<Func<TModel, TProvider>>),
        typeof(Expression<Func<TProvider, TModel>>)
        ])!;

    
}

public abstract class DataTypeConverter : IDataTypeConverter
{
    public DataTypeConverter(LambdaExpression convertToProviderExpression,
        LambdaExpression convertFromProviderExpression)
    {
        ConvertToProviderExpression = convertToProviderExpression;
        ConvertFromProviderExpression = convertFromProviderExpression;
    }
    public Type ModelType => ConvertFromProviderExpression.ReturnType;
    public Type ProviderType => ConvertToProviderExpression.ReturnType;
    public virtual LambdaExpression ConvertToProviderExpression { get; set; }
    public virtual LambdaExpression ConvertFromProviderExpression { get; set; }
    public virtual Func<object?, object?> ConvertToProviderFunc => (Func<object?, object?>)ConvertToProviderExpression.Compile();
    public object? ConvertToProvider(object? value)
        => ConvertToProviderExpression.Compile().DynamicInvoke(value);
    public virtual Func<object?, object?> ConvertFromProviderFunc => (Func<object?, object?>)ConvertFromProviderExpression.Compile();
    public object? ConvertFromProvider(object? value)
        => ConvertFromProviderExpression.Compile().DynamicInvoke(value);
    protected abstract ConstructorInfo _constructorInfo { get; }

    
}

public interface IDataTypeConverter
{
    Type ModelType { get; }
    Type ProviderType { get; }
    LambdaExpression ConvertFromProviderExpression { get; set; }
    LambdaExpression ConvertToProviderExpression { get; set; }
    Func<object?, object?> ConvertToProviderFunc { get; }
    Func<object?, object?> ConvertFromProviderFunc { get; }
    object? ConvertToProvider(object? value);
    object? ConvertFromProvider(object? value);
}
