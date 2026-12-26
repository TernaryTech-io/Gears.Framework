using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// A generated class. Classes are <c>partial</c> by default so developers can add code in their
/// own file without it being overwritten. A class has at most one <see cref="BaseClass"/> and any
/// number of <see cref="CodeStructuredType.BaseInterfaces"/>.
/// </summary>
public class CodeClass : CodeStructuredType, ICodeClass
{
    /// <summary>The class modifiers. Defaults to <see cref="CodeClassModifiers.Partial"/>.</summary>
    [JsonPropertyOrder(-8)]
    public CodeClassModifiers Modifiers { get; set; } = CodeClassModifiers.Partial;

    /// <summary>The base class, e.g. <c>EntityBase</c>. <see langword="null"/> for none.</summary>
    [JsonPropertyOrder(-6)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? BaseClass { get; set; }

    /// <summary>The constructors. Each assigns its parameters to the properties of the same name.</summary>
    [JsonPropertyOrder(1)]
    public List<CodeConstructor> Constructors { get; set; } = [];

    /// <summary>Partial method signatures, implemented by developers in their partial file.</summary>
    [JsonPropertyOrder(2)]
    public List<CodeMethod> Methods { get; set; } = [];

    CodeTypeRef? ICodeClass.BaseClass => BaseClass;
    IEnumerable<ICodeConstructor> ICodeClass.Constructors => Constructors;
    IEnumerable<ICodeMethod> ICodeClass.Methods => Methods;

    /// <summary>Creates a class named <paramref name="name"/>.</summary>
    public static CodeClass Create(string name, CodeAssembly? assembly = null)
        => Create(c =>
        {
            c.Name = name;
            if (assembly != null)
                c.Assembly = assembly;
        });

    /// <summary>Creates and configures a class.</summary>
    public static CodeClass Create(Action<CodeClass> codeAction)
    {
        var codeClass = new CodeClass();
        codeAction(codeClass);
        return codeClass;
    }

    /// <summary>Sets the base class by C# name, e.g. <c>EntityBase</c>.</summary>
    /// <exception cref="CodeSpecException"><paramref name="baseClassName"/> is not a valid type.</exception>
    public void AddBaseClass(string baseClassName)
        => BaseClass = CodeTypeRef.Parse(baseClassName);

    /// <summary>Sets <typeparamref name="T"/> as the base class.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is an interface, struct or sealed class.</exception>
    public void AddBaseClass<T>()
    {
        var type = typeof(T);
        if (!type.IsClass || type.IsSealed)
            throw new ArgumentException($"{type.Name} can't be used as a base class.", nameof(T));
        BaseClass = CodeTypeRef.From(type);
    }

    /// <summary>Whether <see cref="Modifiers"/> includes <paramref name="modifier"/>.</summary>
    public bool Is(CodeClassModifiers modifier) => (Modifiers & modifier) == modifier;
}

/// <summary>A class declared by the spec.</summary>
public interface ICodeClass : ICodeStructuredType
{
    /// <summary>The base class, if any.</summary>
    CodeTypeRef? BaseClass { get; }

    /// <summary>The class modifiers.</summary>
    CodeClassModifiers Modifiers { get; }

    /// <summary>The constructors.</summary>
    IEnumerable<ICodeConstructor> Constructors { get; }

    /// <summary>The partial method signatures.</summary>
    IEnumerable<ICodeMethod> Methods { get; }
}
