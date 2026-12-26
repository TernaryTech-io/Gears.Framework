//using System;
//using System.Collections.Generic;
//using System.Diagnostics.CodeAnalysis;
//using System.Linq;
//using System.Linq.Expressions;
//using System.Reflection;
//using System.Runtime.CompilerServices;
//using System.Text;
//using System.Threading.Tasks;

//namespace Gears.Data.Conversion.DataTypeConverters
//{
//    public class ValueConverter<TModel, TProvider> : ValueConverter
//    {
//        /// <summary>
//        ///     Initializes a new instance of the <see cref="ValueConverter{TModel,TProvider}" /> class.
//        /// </summary>
//        /// <remarks>
//        ///     See <see href="https://aka.ms/efcore-docs-value-converters">EF Core value converters</see> for more information and examples.
//        /// </remarks>
//        /// <param name="convertToProviderExpression">An expression to convert objects when writing data to the store.</param>
//        /// <param name="convertFromProviderExpression">An expression to convert objects when reading data from the store.</param>
//        /// <param name="mappingHints">
//        ///     Hints that can be used by the <see cref="ITypeMappingSource" /> to create data types with appropriate
//        ///     facets for the converted data.
//        /// </param>
//        public ValueConverter(
//            Expression<Func<TModel, TProvider>> convertToProviderExpression,
//            Expression<Func<TProvider, TModel>> convertFromProviderExpression,
//            ConverterMappingHints? mappingHints = null)
//            : base(convertToProviderExpression, convertFromProviderExpression, mappingHints)
//        {
//        }
//        [EntityFrameworkInternal]
//        public ValueConverter(
//            Expression<Func<TModel, TProvider>> convertToProviderExpression,
//            Expression<Func<TProvider, TModel>> convertFromProviderExpression,
//            bool convertsNulls,
//            ConverterMappingHints? mappingHints = null)
//            : base(convertToProviderExpression, convertFromProviderExpression, convertsNulls, mappingHints)
//        {
//        }

//        private static Func<object?, object?> SanitizeConverter<TIn, TOut>(
//            Func<TIn, TOut> convertFunc,
//            bool convertsNulls)
//            => convertsNulls
//                ? v => convertFunc((TIn)v!)
//                : v => v == null
//                    ? null
//                    : convertFunc(Sanitize<TIn>(v));

//        private static readonly bool UseOldBehavior38008 =
//            AppContext.TryGetSwitch("Microsoft.EntityFrameworkCore.Issue38008", out var enabled) && enabled;

//        private static T Sanitize<T>(object value)
//        {
//            var unwrappedType = typeof(T).UnwrapNullableType();

//            if (unwrappedType.IsInstanceOfType(value))
//            {
//                return (T)value;
//            }

//            // Convert.ChangeType cannot convert to enum types; use Enum.ToObject instead, which handles
//            // conversion from different enum types (with the same underlying type) or from integral types.
//            if (!UseOldBehavior38008 && unwrappedType.IsEnum)
//            {
//                return (T)Enum.ToObject(unwrappedType, value);
//            }

//            return (T)Convert.ChangeType(value, unwrappedType);
//        }

//        [field: AllowNull, MaybeNull]
//        public override Func<object?, object?> ConvertToProvider
//            => NonCapturingLazyInitializer.EnsureInitialized(
//                ref field, this, static c => SanitizeConverter(c.ConvertToProviderTyped, c.ConvertsNulls));

//        [field: AllowNull, MaybeNull]
//        public override Func<object?, object?> ConvertFromProvider
//            => NonCapturingLazyInitializer.EnsureInitialized(
//                ref field, this, static c => SanitizeConverter(c.ConvertFromProviderTyped, c.ConvertsNulls));

//        [field: AllowNull, MaybeNull]
//        public virtual Func<TModel, TProvider> ConvertToProviderTyped
//            => NonCapturingLazyInitializer.EnsureInitialized(
//                ref field, this, static c => c.ConvertToProviderExpression.Compile());

//        [field: AllowNull, MaybeNull]
//        public virtual Func<TProvider, TModel> ConvertFromProviderTyped
//            => NonCapturingLazyInitializer.EnsureInitialized(
//                ref field, this, static c => c.ConvertFromProviderExpression.Compile());

//        public new virtual Expression<Func<TModel, TProvider>> ConvertToProviderExpression
//            => (Expression<Func<TModel, TProvider>>)base.ConvertToProviderExpression;

//        public new virtual Expression<Func<TProvider, TModel>> ConvertFromProviderExpression
//            => (Expression<Func<TProvider, TModel>>)base.ConvertFromProviderExpression;
//        public override Type ModelClrType
//            => typeof(TModel);

//        public override Type ProviderClrType
//            => typeof(TProvider);

//        private readonly ConstructorInfo _constructorInfo = typeof(ValueConverter<TModel, TProvider>).GetConstructor(
//        [
//            typeof(Expression<Func<TModel, TProvider>>),
//        typeof(Expression<Func<TProvider, TModel>>)
//        ])!;

//        /// <inheritdoc />
//        public override Expression ConstructorExpression
//            => Expression.New(
//                _constructorInfo,
//                ConvertToProviderExpression,
//                ConvertFromProviderExpression,
//                MappingHints != null
//                    ? Expression.New(
//                        MappingHintsCtor,
//                        Expression.Constant(MappingHints.Size, typeof(int?)),
//                        Expression.Constant(MappingHints.Precision, typeof(int?)),
//                        Expression.Constant(MappingHints.Scale, typeof(int?)),
//                        Expression.Constant(MappingHints.IsUnicode, typeof(bool?)),
//                        // valueGeneratorFactory is difficult to build using Expression trees and is obsolete
//                        Expression.Default(typeof(Func<IProperty, IEntityType, ValueGenerator>)))
//                    : Expression.Default(typeof(ConverterMappingHints)));
//    }
//}

//public abstract class ValueConverter
//{
//    protected ValueConverter(
//        LambdaExpression convertToProviderExpression,
//        LambdaExpression convertFromProviderExpression)
//        : this(convertToProviderExpression, convertFromProviderExpression, false)
//    {
//    }

//    protected ValueConverter(
//        LambdaExpression convertToProviderExpression,
//        LambdaExpression convertFromProviderExpression,
//        bool convertsNulls)
//    {
//        Check.NotNull(convertToProviderExpression);
//        Check.NotNull(convertFromProviderExpression);

//        ConvertToProviderExpression = convertToProviderExpression;
//        ConvertFromProviderExpression = convertFromProviderExpression;
//        ConvertsNulls = convertsNulls;
//    }
//    public abstract Func<object?, object?> ConvertToProvider { get; }
//    public abstract Func<object?, object?> ConvertFromProvider { get; }
//    public virtual LambdaExpression ConvertToProviderExpression { get; }
//    public virtual LambdaExpression ConvertFromProviderExpression { get; }

//    public abstract Type ModelClrType { get; }
//    public abstract Type ProviderClrType { get; }
//    public virtual bool ConvertsNulls { get; }

//    protected static Type CheckTypeSupported(
//        Type type,
//        Type converterType,
//        params Type[] supportedTypes)
//    {
//        Check.NotNull(type);
//        Check.NotNull(converterType);
//        Check.NotEmpty(supportedTypes);

//        if (!supportedTypes.Contains(type))
//        {
//            throw new InvalidOperationException(
//                CoreStrings.ConverterBadType(
//                    converterType.ShortDisplayName(),
//                    type.ShortDisplayName(),
//                    string.Join(", ", supportedTypes.Select(t => $"'{t.ShortDisplayName()}'"))));
//        }

//        return type;
//    }

//    public virtual ValueConverter ComposeWith(
//        ValueConverter? secondConverter)
//    {
//        if (secondConverter == null)
//        {
//            return this;
//        }

//        if (ProviderClrType.UnwrapNullableType() != secondConverter.ModelClrType.UnwrapNullableType())
//        {
//            throw new ArgumentException(
//                CoreStrings.ConvertersCannotBeComposed(
//                    ModelClrType.ShortDisplayName(),
//                    ProviderClrType.ShortDisplayName(),
//                    secondConverter.ModelClrType.ShortDisplayName(),
//                    secondConverter.ProviderClrType.ShortDisplayName()));
//        }

//        if (!RuntimeFeature.IsDynamicCodeSupported)
//        {
//            throw new InvalidOperationException(CoreStrings.NativeAotNoCompiledModel);
//        }

//        var firstConverter
//            = ProviderClrType.IsNullableType()
//            && !secondConverter.ModelClrType.IsNullableType()
//                ? ComposeWith(
//                    (ValueConverter)Activator.CreateInstance(
//                        typeof(CastingConverter<,>).MakeGenericType(
//                            ProviderClrType,
//                            secondConverter.ModelClrType),
//                        MappingHints)!)
//                : this;

//        return (ValueConverter)Activator.CreateInstance(
//            typeof(CompositeValueConverter<,,>).MakeGenericType(
//                firstConverter.ModelClrType,
//                firstConverter.ProviderClrType,
//                secondConverter.ProviderClrType),
//            firstConverter,
//            secondConverter,
//            secondConverter.MappingHints == null
//                ? firstConverter.MappingHints
//                : secondConverter.MappingHints.With(firstConverter.MappingHints))!;
//    }

//    public abstract Expression ConstructorExpression { get; }
//}

//internal static class NonCapturingLazyInitializer
//{
//    public static TValue EnsureInitialized<TParam, TValue>(
//        [NotNull] ref TValue? target,
//        TParam param,
//        Func<TParam, TValue> valueFactory)
//        where TValue : class
//    {
//        var tmp = Volatile.Read(ref target);
//        if (tmp != null)
//        {
//            //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//            return tmp;
//        }

//        Interlocked.CompareExchange(ref target, valueFactory(param), null);

//        return target;
//    }

//    public static TValue EnsureInitialized<TParam1, TParam2, TValue>(
//        [NotNull] ref TValue? target,
//        TParam1 param1,
//        TParam2 param2,
//        Func<TParam1, TParam2, TValue> valueFactory)
//        where TValue : class
//    {
//        var tmp = Volatile.Read(ref target);
//        if (tmp != null)
//        {
//            //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//            return tmp;
//        }

//        Interlocked.CompareExchange(ref target, valueFactory(param1, param2), null);

//        return target;
//    }

//    public static TValue EnsureInitialized<TParam1, TParam2, TParam3, TValue>(
//        [NotNull] ref TValue? target,
//        TParam1 param1,
//        TParam2 param2,
//        TParam3 param3,
//        Func<TParam1, TParam2, TParam3, TValue> valueFactory)
//        where TValue : class
//    {
//        var tmp = Volatile.Read(ref target);
//        if (tmp != null)
//        {
//            //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//            return tmp;
//        }

//        Interlocked.CompareExchange(ref target, valueFactory(param1, param2, param3), null);

//        return target;
//    }

//    public static TValue EnsureInitialized<TParam, TValue>(
//        ref TValue target,
//        ref bool initialized,
//        TParam param,
//        Func<TParam, TValue> valueFactory)
//        where TValue : class?
//    {
//        var alreadyInitialized = Volatile.Read(ref initialized);
//        if (alreadyInitialized)
//        {
//            var value = Volatile.Read(ref target);
//           //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//           // Check.DebugAssert(value != null, $"value was null in {nameof(EnsureInitialized)} after check");
//            return value;
//        }

//        Volatile.Write(ref target, valueFactory(param));
//        Volatile.Write(ref initialized, true);

//        return target;
//    }

//    public static TValue EnsureInitialized<TValue>(
//        [NotNull] ref TValue? target,
//        TValue value)
//        where TValue : class
//    {
//        var tmp = Volatile.Read(ref target);
//        if (tmp != null)
//        {
//            //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//            return tmp;
//        }

//        Interlocked.CompareExchange(ref target, value, null);

//        return target;
//    }

//    public static TValue EnsureInitialized<TParam, TValue>(
//        [NotNull] ref TValue? target,
//        TParam param,
//        Action<TParam> valueFactory)
//        where TValue : class
//    {
//        var tmp = Volatile.Read(ref target);
//        if (tmp != null)
//        {
//            //Check.DebugAssert(target != null, $"target was null in {nameof(EnsureInitialized)} after check");
//            return tmp;
//        }

//        valueFactory(param);

//        var tmp2 = Volatile.Read(ref target);
//        //Check.DebugAssert(
//            //target != null && tmp2 != null,
//            //$"{nameof(valueFactory)} did not initialize {nameof(target)} in {nameof(EnsureInitialized)}");
//        return tmp2;
//    }
//}
