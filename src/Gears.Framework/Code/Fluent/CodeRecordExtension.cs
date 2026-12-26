using System.Globalization;

namespace Gears.Code;

/// <summary>
/// The fluent API for building specs. Methods that apply to several element types are generic
/// over the element, so they return the type they were called on.
/// </summary>
public static class CodeRecordExtension
{
    #region CodeAssembly
    /// <summary>Sets the version.</summary>
    public static CodeAssembly WithVersion(this CodeAssembly _this, long major, long minor, long patch, bool released = false)
    {
        _this.Major = major;
        _this.Minor = minor;
        _this.Patch = patch;
        _this.Released = released;
        return _this;
    }

    /// <summary>Sets the namespace types are generated in by default.</summary>
    public static CodeAssembly WithRootNamespace(this CodeAssembly _this, string rootNamespace)
    {
        _this.RootNamespace = rootNamespace;
        return _this;
    }

    /// <summary>Replaces the target frameworks.</summary>
    public static CodeAssembly TargetsFrameworks(this CodeAssembly _this, params string[] targetFrameworks)
    {
        _this.TargetFrameworks = [.. targetFrameworks];
        return _this;
    }

    /// <summary>Imports an extra namespace.</summary>
    public static CodeAssembly WithUsing(this CodeAssembly _this, string @namespace)
    {
        if (!_this.Usings.Contains(@namespace))
            _this.Usings.Add(@namespace);
        return _this;
    }

    /// <summary>Adds a reference unless an equal one exists.</summary>
    public static CodeAssembly HasReference(this CodeAssembly _this, CodeReference reference)
        => _this.AddReference(reference);

    /// <summary>Adds a class.</summary>
    public static CodeAssembly HasClass(this CodeAssembly _this, CodeClass codeClass)
    {
        _this.Classes.Add(codeClass);
        return _this.Link();
    }

    /// <summary>Creates, configures and adds a class.</summary>
    public static CodeAssembly HasClass(this CodeAssembly _this, Action<CodeClass> action)
        => _this.HasClass(CodeClass.Create(action));

    /// <summary>Adds a new class named <paramref name="name"/> and returns it.</summary>
    public static CodeClass HasClass(this CodeAssembly _this, string name)
    {
        var codeClass = CodeClass.Create(name);
        _this.HasClass(codeClass);
        return codeClass;
    }

    /// <summary>Adds an enum.</summary>
    public static CodeAssembly HasEnum(this CodeAssembly _this, CodeEnum codeEnum)
    {
        _this.Enums.Add(codeEnum);
        return _this.Link();
    }

    /// <summary>Creates, configures and adds an enum.</summary>
    public static CodeAssembly HasEnum(this CodeAssembly _this, Action<CodeEnum> action)
        => _this.HasEnum(CodeEnum.Create(action));

    /// <summary>Adds a new enum named <paramref name="name"/> and returns it.</summary>
    public static CodeEnum HasEnum(this CodeAssembly _this, string name)
    {
        var codeEnum = CodeEnum.Create(name);
        _this.HasEnum(codeEnum);
        return codeEnum;
    }

    /// <summary>Adds an assembly-level attribute.</summary>
    public static CodeAssembly HasAttribute(this CodeAssembly _this, CodeAttribute attribute)
    {
        _this.Attributes.Add(attribute);
        return _this;
    }

    /// <summary>Adds an assembly-level attribute of type <typeparamref name="T"/>, configured by <paramref name="action"/>.</summary>
    public static CodeAssembly HasAttribute<T>(this CodeAssembly _this, Action<CodeAttribute> action) where T : Attribute
    {
        var attribute = CodeAttribute.Create<T>();
        action(attribute);
        return _this.HasAttribute(attribute);
    }

    /// <summary>Adds an assembly-level attribute of type <typeparamref name="T"/> and returns it.</summary>
    public static CodeAttribute HasAttribute<T>(this CodeAssembly _this) where T : Attribute
    {
        var attribute = CodeAttribute.Create<T>();
        _this.HasAttribute(attribute);
        return attribute;
    }
    #endregion

    #region Any element
    /// <summary>Sets the XML doc summary.</summary>
    public static TElement WithDescription<TElement>(this TElement _this, string description) where TElement : CodeBase
    {
        _this.Description = description;
        return _this;
    }

    /// <summary>Adds an attribute.</summary>
    public static TElement HasAttribute<TElement>(this TElement _this, CodeAttribute attribute) where TElement : CodeBase
    {
        _this.Attributes.Add(attribute);
        return _this;
    }

    /// <summary>Creates, configures and adds an attribute.</summary>
    public static TElement HasAttribute<TElement>(this TElement _this, Action<CodeAttribute> action) where TElement : CodeBase
        => _this.HasAttribute(CodeAttribute.Create(action));

    /// <summary>Adds an attribute of type <typeparamref name="TAttribute"/> and returns it, to add arguments.</summary>
    public static CodeAttribute HasAttribute<TAttribute>(this CodeBase _this) where TAttribute : Attribute
    {
        var attribute = CodeAttribute.Create<TAttribute>();
        _this.Attributes.Add(attribute);
        return attribute;
    }
    #endregion

    #region Classes and interfaces
    /// <summary>Adds a property.</summary>
    public static TType HasProperty<TType>(this TType _this, CodeProperty property) where TType : CodeStructuredType
    {
        property.Assembly = _this.Assembly;
        property.DeclaringType = _this;
        _this.Properties.Add(property);
        return _this;
    }

    /// <summary>Creates, configures and adds a property.</summary>
    public static TType HasProperty<TType>(this TType _this, Action<CodeProperty> action) where TType : CodeStructuredType
        => _this.HasProperty(CodeProperty.Create(action));

    /// <summary>Adds a property of type <typeparamref name="T"/> and returns it.</summary>
    public static CodeProperty HasProperty<T>(this CodeStructuredType _this, string name)
    {
        var property = CodeProperty.Create<T>(name);
        _this.HasProperty(property);
        return property;
    }
    #endregion

    #region CodeClass
    /// <summary>Replaces the class modifiers.</summary>
    public static CodeClass WithModifiers(this CodeClass _this, CodeClassModifiers modifiers)
    {
        _this.Modifiers = modifiers;
        return _this;
    }

    /// <summary>Adds a constructor.</summary>
    public static CodeClass HasConstructor(this CodeClass _this, CodeConstructor constructor)
    {
        constructor.Assembly = _this.Assembly;
        constructor.DeclaringType = _this;
        _this.Constructors.Add(constructor);
        return _this;
    }

    /// <summary>Creates, configures and adds a constructor.</summary>
    public static CodeClass HasConstructor(this CodeClass _this, Action<CodeConstructor> action)
        => _this.HasConstructor(CodeConstructor.Create(action));

    /// <summary>
    /// Adds a constructor that takes and assigns the named properties, with parameter types
    /// copied from them. No names gives a parameterless constructor.
    /// </summary>
    /// <exception cref="ArgumentException">A name matches no property already on the class.</exception>
    public static CodeClass HasConstructor(this CodeClass _this, params string[] propertyNames)
    {
        var constructor = new CodeConstructor();
        foreach (var name in propertyNames)
        {
            var property = _this.Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Class '{_this.Name}' has no property '{name}'.", nameof(propertyNames));
            constructor.HasParameter(new CodeParameter { Name = property.Name, Type = property.Type.Clone() });
        }
        return _this.HasConstructor(constructor);
    }

    /// <summary>Adds a partial method signature.</summary>
    public static CodeClass HasMethod(this CodeClass _this, CodeMethod method)
    {
        method.Assembly = _this.Assembly;
        method.DeclaringType = _this;
        _this.Methods.Add(method);
        return _this;
    }

    /// <summary>Creates, configures and adds a partial method signature.</summary>
    public static CodeClass HasMethod(this CodeClass _this, Action<CodeMethod> action)
        => _this.HasMethod(CodeMethod.Create(action));

    /// <summary>Adds a partial method named <paramref name="name"/> and returns it.</summary>
    public static CodeMethod HasMethod(this CodeClass _this, string name)
    {
        var method = new CodeMethod { Name = name };
        _this.HasMethod(method);
        return method;
    }
    #endregion

    #region Properties and parameters
    /// <summary>Marks the type nullable.</summary>
    public static TElement Nullable<TElement>(this TElement _this) where TElement : CodeTypeBase
    {
        _this.Type.Nullable = true;
        return _this;
    }

    /// <summary>Sets the type to <typeparamref name="T"/>, keeping nullability already set.</summary>
    public static CodeProperty WithType<T>(this CodeProperty _this)
    {
        _this.SetType<T>();
        return _this;
    }

    /// <summary>Sets the type to <typeparamref name="T"/>, keeping nullability already set.</summary>
    public static CodeParameter WithType<T>(this CodeParameter _this)
    {
        _this.SetType<T>();
        return _this;
    }

    /// <summary>Sets the type by C# name, e.g. <c>List&lt;Key&gt;</c>, keeping nullability already set.</summary>
    public static TElement WithType<TElement>(this TElement _this, string typeName) where TElement : CodeTypeBase
    {
        _this.SetType(typeName);
        return _this;
    }

    /// <summary>Sets the type, keeping nullability already set.</summary>
    public static TElement WithType<TElement>(this TElement _this, CodeTypeRef type) where TElement : CodeTypeBase
    {
        _this.SetType(type);
        return _this;
    }

    /// <summary>Wraps the current type in an array: <c>T</c> becomes <c>T[]</c>, or <c>T[]?</c> when <paramref name="nullable"/>.</summary>
    public static TElement IsArray<TElement>(this TElement _this, bool nullable = false) where TElement : CodeTypeBase
    {
        var array = CodeTypeRef.ArrayOf(_this.Type);
        array.Nullable = nullable;
        _this.Type = array;
        return _this;
    }

    /// <summary>Wraps the current type in a list: <c>T</c> becomes <c>List&lt;T&gt;</c>, or <c>List&lt;T&gt;?</c> when <paramref name="nullable"/>.</summary>
    public static TElement IsList<TElement>(this TElement _this, bool nullable = false) where TElement : CodeTypeBase
    {
        var list = CodeTypeRef.ListOf(_this.Type);
        list.Nullable = nullable;
        _this.Type = list;
        return _this;
    }

    /// <summary>Sets the property name.</summary>
    public static CodeProperty WithName(this CodeProperty _this, string name)
    {
        _this.Name = name;
        return _this;
    }

    /// <summary>Records the name the property had in its source (CSV header, column name).</summary>
    public static CodeProperty WithSourceName(this CodeProperty _this, string sourceName)
    {
        _this.SourceName = sourceName;
        return _this;
    }

    /// <summary>Marks the property <c>required</c>.</summary>
    public static CodeProperty IsRequired(this CodeProperty _this)
    {
        _this.Required = true;
        return _this;
    }

    /// <summary>Sets the initializer expression, e.g. <c>"\"n/a\""</c> or <c>"new()"</c>.</summary>
    public static CodeProperty HasDefaultValue(this CodeProperty _this, string defaultValue)
    {
        _this.DefaultValue = defaultValue;
        return _this;
    }

    /// <summary>Sets the accessors.</summary>
    public static CodeProperty WithAccessors(this CodeProperty _this, CodePropertyAccessors accessors)
    {
        _this.Accessors = accessors;
        return _this;
    }

    /// <summary>Sets the parameter name.</summary>
    public static CodeParameter WithName(this CodeParameter _this, string name)
    {
        _this.Name = name;
        return _this;
    }

    /// <summary>Sets the default value expression.</summary>
    public static CodeParameter WithDefaultValue(this CodeParameter _this, string defaultValue)
    {
        _this.DefaultValue = defaultValue;
        return _this;
    }

    /// <summary>Sets the parameter's position.</summary>
    public static CodeParameter Order(this CodeParameter _this, long order)
    {
        _this.Order = order;
        return _this;
    }

    /// <summary>Sets the <c>ref</c>/<c>out</c>/<c>in</c>/<c>params</c> modifier.</summary>
    public static CodeParameter WithModifier(this CodeParameter _this, CodeParameterModifier modifier)
    {
        _this.Modifier = modifier;
        return _this;
    }
    #endregion

    #region CodeAttribute
    /// <summary>Adds an argument.</summary>
    public static CodeAttribute HasArgument(this CodeAttribute _this, CodeArgument codeArgument)
    {
        _this.Arguments.Add(codeArgument);
        return _this;
    }

    /// <summary>Creates, configures and adds an argument.</summary>
    public static CodeAttribute HasArgument(this CodeAttribute _this, Action<CodeArgument> action)
        => _this.HasArgument(CodeArgument.Create(action));

    /// <summary>Adds an argument of type <typeparamref name="T"/> and returns it.</summary>
    public static CodeArgument HasArgument<T>(this CodeAttribute _this)
    {
        var argument = CodeArgument.Create<T>();
        _this.Arguments.Add(argument);
        return argument;
    }

    /// <summary>Adds the next positional argument; see <see cref="WithValue"/> for how values are written.</summary>
    public static CodeAttribute HasPositionalArgument(this CodeAttribute _this, object? value)
    {
        var order = _this.Arguments.Count(a => a.ArgumentFormat == CodeArgumentFormat.ValueLiteral);
        return _this.HasArgument(new CodeArgument().FormatValueLiteral().WithOrder(order).WithValue(value));
    }

    /// <summary>Adds a property assignment (<c>Name = value</c>); see <see cref="WithValue"/> for how values are written.</summary>
    public static CodeAttribute HasNamedArgument(this CodeAttribute _this, string name, object? value)
    {
        var order = _this.Arguments.Count(a => a.ArgumentFormat == CodeArgumentFormat.NameEquals);
        return _this.HasArgument(new CodeArgument().FormatWithNameEquals(name).WithOrder(order).WithValue(value));
    }
    #endregion

    #region CodeArgument
    /// <summary>
    /// Sets the value from a CLR value, choosing <see cref="CodeArgument.Kind"/> and
    /// <see cref="CodeArgument.Type"/> from it: <see langword="null"/> → <c>Null</c>; an enum →
    /// <c>Enum</c>; a <see cref="System.Type"/> → <c>TypeOf</c>; an array → <c>Array</c>; strings,
    /// chars, bools and numbers → <c>Literal</c> (formatted with the invariant culture).
    /// </summary>
    /// <exception cref="ArgumentException">The value isn't one of those; use <see cref="WithExpression"/>.</exception>
    public static CodeArgument WithValue(this CodeArgument _this, object? value)
    {
        switch (value)
        {
            case null:
                _this.Kind = CodeArgumentKind.Null;
                _this.Value = null;
                break;
            case Enum enumValue:
                _this.Kind = CodeArgumentKind.Enum;
                _this.Type = CodeTypeRef.From(enumValue.GetType());
                _this.Value = enumValue.ToString();
                break;
            case Type type:
                _this.Kind = CodeArgumentKind.TypeOf;
                _this.Value = CodeTypeRef.From(type).ToString(qualified: true);
                break;
            case Array array:
                _this.Kind = CodeArgumentKind.Array;
                _this.Type = CodeTypeRef.From(array.GetType().GetElementType()!);
                _this.Items = array.Cast<object?>().Select(item => new CodeArgument().WithValue(item)).ToList();
                break;
            case string text:
                _this.Kind = CodeArgumentKind.Literal;
                _this.Type = CodeTypeRef.String;
                _this.Value = text;
                break;
            case bool flag:
                _this.Kind = CodeArgumentKind.Literal;
                _this.Type = CodeTypeRef.Bool;
                _this.Value = flag ? "true" : "false";
                break;
            case char or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                _this.Kind = CodeArgumentKind.Literal;
                _this.Type = CodeTypeRef.From(value.GetType());
                _this.Value = Convert.ToString(value, CultureInfo.InvariantCulture);
                break;
            default:
                throw new ArgumentException($"A {value.GetType().Name} can't be an attribute argument. Use WithExpression.", nameof(value));
        }
        return _this;
    }

    /// <summary>Sets a verbatim C# expression as the value. It must be a compile-time constant.</summary>
    public static CodeArgument WithExpression(this CodeArgument _this, string expression)
    {
        _this.Kind = CodeArgumentKind.Expression;
        _this.Value = expression;
        return _this;
    }

    /// <summary>Sets the position among arguments of the same format.</summary>
    public static CodeArgument WithOrder(this CodeArgument _this, long order)
    {
        _this.Order = order;
        return _this;
    }

    /// <summary>Writes the argument as a property assignment, <c>Name = value</c>.</summary>
    public static CodeArgument FormatWithNameEquals(this CodeArgument _this, string name)
    {
        _this.Name = name;
        _this.ArgumentFormat = CodeArgumentFormat.NameEquals;
        return _this;
    }

    /// <summary>Writes the argument as a named constructor argument, <c>name: value</c>.</summary>
    public static CodeArgument FormatWithNameColon(this CodeArgument _this, string name)
    {
        _this.Name = name;
        _this.ArgumentFormat = CodeArgumentFormat.NameColon;
        return _this;
    }

    /// <summary>Writes the argument positionally.</summary>
    public static CodeArgument FormatValueLiteral(this CodeArgument _this)
    {
        _this.ArgumentFormat = CodeArgumentFormat.ValueLiteral;
        return _this;
    }
    #endregion

    #region CodeMethod
    /// <summary>Sets the method name.</summary>
    public static CodeMethod WithName(this CodeMethod _this, string name)
    {
        _this.Name = name;
        return _this;
    }

    /// <summary>Sets the return type to <typeparamref name="T"/>. Methods that return a value must <see cref="RequiresImplementation"/>.</summary>
    public static CodeMethod Returns<T>(this CodeMethod _this)
        => _this.Returns(CodeTypeRef.From<T>());

    /// <summary>Sets the return type. Methods that return a value must <see cref="RequiresImplementation"/>.</summary>
    public static CodeMethod Returns(this CodeMethod _this, CodeTypeRef returnType)
    {
        _this.ReturnType = returnType.Clone();
        return _this;
    }

    /// <summary>Makes the method return <c>Task</c>/<c>Task&lt;T&gt;</c>. Also requires implementation.</summary>
    public static CodeMethod Asynchronous(this CodeMethod _this)
    {
        _this.Asynchronous = true;
        _this.RequiresImplementation = true;
        return _this;
    }

    /// <summary>Makes developers implement the method (public extended partial method) instead of optionally hooking it.</summary>
    public static CodeMethod RequiresImplementation(this CodeMethod _this)
    {
        _this.RequiresImplementation = true;
        return _this;
    }

    /// <summary>Adds a parameter at the next position.</summary>
    public static CodeMethod HasParameter(this CodeMethod _this, CodeParameter parameter)
    {
        parameter.Order = _this.Parameters.Count;
        parameter.Assembly = _this.Assembly;
        _this.Parameters.Add(parameter);
        return _this;
    }

    /// <summary>Creates, configures and adds a parameter.</summary>
    public static CodeMethod HasParameter(this CodeMethod _this, Action<CodeParameter> action)
        => _this.HasParameter(CodeParameter.Create(action));

    /// <summary>Adds a parameter of type <typeparamref name="T"/> and returns it.</summary>
    public static CodeParameter HasParameter<T>(this CodeMethod _this, string name)
    {
        var parameter = CodeParameter.Create<T>(name);
        _this.HasParameter(parameter);
        return parameter;
    }
    #endregion

    #region CodeConstructor
    /// <summary>
    /// Adds a parameter at the next position. It must match a property by name, or be passed to
    /// the initializer (<see cref="CallsBase"/>, <see cref="CallsThis"/>).
    /// </summary>
    public static CodeConstructor HasParameter(this CodeConstructor _this, CodeParameter parameter)
    {
        parameter.Order = _this.Parameters.Count;
        parameter.Assembly = _this.Assembly;
        _this.Parameters.Add(parameter);
        return _this;
    }

    /// <summary>Adds a parameter of type <typeparamref name="T"/> at the next position.</summary>
    public static CodeConstructor HasParameter<T>(this CodeConstructor _this, string name)
        => _this.HasParameter(CodeParameter.Create<T>(name));

    /// <summary>Calls <c>base(...)</c> with <paramref name="arguments"/>, C# expressions such as parameter names.</summary>
    public static CodeConstructor CallsBase(this CodeConstructor _this, params string[] arguments)
    {
        _this.Initializer = CodeConstructorInitializer.Base(arguments);
        return _this;
    }

    /// <summary>Calls <c>this(...)</c> with <paramref name="arguments"/>, C# expressions such as parameter names.</summary>
    public static CodeConstructor CallsThis(this CodeConstructor _this, params string[] arguments)
    {
        _this.Initializer = CodeConstructorInitializer.This(arguments);
        return _this;
    }
    #endregion

    #region CodeEnum
    /// <summary>Adds a member, optionally with an explicit value.</summary>
    public static CodeEnum HasMember(this CodeEnum _this, string name, long? value = null, string? description = null)
    {
        _this.Members.Add(new CodeEnumMember { Name = name, Value = value, Description = description, Assembly = _this.Assembly });
        return _this;
    }

    /// <summary>Makes the enum a bit field (<c>[Flags]</c>).</summary>
    public static CodeEnum IsFlags(this CodeEnum _this)
    {
        _this.Flags = true;
        return _this;
    }

    /// <summary>Sets the underlying integral type.</summary>
    public static CodeEnum WithUnderlyingType<T>(this CodeEnum _this) where T : struct
    {
        _this.UnderlyingType = CodeTypeRef.From<T>();
        return _this;
    }
    #endregion
}
