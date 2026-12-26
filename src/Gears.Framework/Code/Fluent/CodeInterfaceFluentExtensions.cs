namespace Gears.Code;

/// <summary>
/// Fluent API for interfaces and for the base class / base interfaces of classes. Properties
/// and attributes are added with the generic methods in <see cref="CodeRecordExtension"/>.
/// </summary>
public static class CodeInterfaceFluentExtensions
{
    #region CodeAssembly
    /// <summary>Adds an interface to the assembly.</summary>
    public static CodeAssembly HasInterface(this CodeAssembly _this, CodeInterface codeInterface)
    {
        _this.Interfaces.Add(codeInterface);
        return _this.Link();
    }

    /// <summary>Creates, configures and adds an interface to the assembly.</summary>
    public static CodeAssembly HasInterface(this CodeAssembly _this, Action<CodeInterface> action)
        => _this.HasInterface(CodeInterface.Create(action));

    /// <summary>Adds a new interface named <paramref name="name"/> and returns it.</summary>
    public static CodeInterface HasInterface(this CodeAssembly _this, string name)
    {
        var codeInterface = CodeInterface.Create(name);
        _this.HasInterface(codeInterface);
        return codeInterface;
    }
    #endregion

    #region CodeInterface
    /// <summary>Adds a base interface by C# name.</summary>
    public static CodeInterface HasBaseInterface(this CodeInterface _this, string interfaceName)
    {
        _this.AddBaseInterface(interfaceName);
        return _this;
    }

    /// <summary>Adds a base interface, e.g. another spec interface's <see cref="CodeTypeDefinition.ToTypeRef"/>.</summary>
    public static CodeInterface HasBaseInterface(this CodeInterface _this, CodeTypeRef interfaceType)
    {
        _this.AddBaseInterface(interfaceType);
        return _this;
    }

    /// <summary>Adds <typeparamref name="T"/> as a base interface.</summary>
    public static CodeInterface HasBaseInterface<T>(this CodeInterface _this)
    {
        _this.AddBaseInterface<T>();
        return _this;
    }
    #endregion

    #region CodeClass
    /// <summary>Sets the class's base class by C# name.</summary>
    public static CodeClass HasBaseClass(this CodeClass _this, string baseClassName)
    {
        _this.AddBaseClass(baseClassName);
        return _this;
    }

    /// <summary>Sets <typeparamref name="T"/> (e.g. a domain base class) as the class's base class.</summary>
    public static CodeClass HasBaseClass<T>(this CodeClass _this) where T : class
    {
        _this.AddBaseClass<T>();
        return _this;
    }

    /// <summary>Adds an interface the class implements, by C# name.</summary>
    public static CodeClass HasBaseInterface(this CodeClass _this, string interfaceName)
    {
        _this.AddBaseInterface(interfaceName);
        return _this;
    }

    /// <summary>Adds an interface the class implements, e.g. a spec interface's <see cref="CodeTypeDefinition.ToTypeRef"/>.</summary>
    public static CodeClass HasBaseInterface(this CodeClass _this, CodeTypeRef interfaceType)
    {
        _this.AddBaseInterface(interfaceType);
        return _this;
    }

    /// <summary>Adds <typeparamref name="T"/> (e.g. a domain interface) as an interface the class implements.</summary>
    public static CodeClass HasBaseInterface<T>(this CodeClass _this)
    {
        _this.AddBaseInterface<T>();
        return _this;
    }
    #endregion
}
