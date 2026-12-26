using System.Text.Json.Serialization;

namespace Gears.Code;

/// <summary>
/// A partial method signature. The spec never holds method bodies: developers implement the
/// method in their own partial class file.
/// <list type="bullet">
/// <item>By default the method is a hook, <c>partial void Name(...)</c>: optional to implement, so
/// it must return <c>void</c> and can't have <c>out</c> parameters.</item>
/// <item>With <see cref="RequiresImplementation"/>, it is <c>public partial T Name(...)</c>: the
/// developer must implement it or the project won't compile.</item>
/// </list>
/// </summary>
public class CodeMethod : CodeBase, ICodeMethod
{
    private static readonly CodeTypeRef Task = new("Task", "System.Threading.Tasks");

    /// <summary>The method name. Converted to a PascalCase identifier when generated.</summary>
    [JsonPropertyOrder(-10)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The return type. <see langword="null"/> for <c>void</c> (or <c>Task</c> when <see cref="Asynchronous"/>).</summary>
    [JsonPropertyOrder(-9)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeTypeRef? ReturnType { get; set; }

    /// <summary>Whether the method returns <c>Task</c>/<c>Task&lt;ReturnType&gt;</c>. Requires <see cref="RequiresImplementation"/>.</summary>
    [JsonPropertyOrder(-8)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Asynchronous { get; set; }

    /// <summary>Whether developers must implement the method (a public extended partial method) rather than optionally hook it.</summary>
    [JsonPropertyOrder(-7)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresImplementation { get; set; }

    /// <summary>The parameters.</summary>
    [JsonPropertyOrder(0)]
    public List<CodeParameter> Parameters { get; set; } = [];

    /// <summary>The declaring class. Not serialized; see <see cref="CodeAssembly.Link"/>.</summary>
    [JsonIgnore]
    public CodeClass? DeclaringType { get; set; }

    IEnumerable<ICodeParameter> ICodeMethod.Parameters => Parameters;

    /// <summary>
    /// The type the generated signature returns: <see cref="ReturnType"/> or <c>void</c>, wrapped
    /// in <c>Task</c> when <see cref="Asynchronous"/>.
    /// </summary>
    public CodeTypeRef GetEffectiveReturnType()
    {
        if (!Asynchronous)
            return ReturnType?.Clone() ?? CodeTypeRef.Void;
        var task = Task.Clone();
        if (ReturnType is not null)
            task.TypeArguments.Add(ReturnType.Clone());
        return task;
    }

    /// <summary>Creates and configures a method.</summary>
    public static CodeMethod Create(Action<CodeMethod> action)
    {
        var method = new CodeMethod();
        action(method);
        return method;
    }
}

/// <summary>A method signature declared by the spec.</summary>
public interface ICodeMethod : ICodeBase
{
    /// <summary>The method name.</summary>
    string Name { get; }

    /// <summary>The return type, or <see langword="null"/> for void.</summary>
    CodeTypeRef? ReturnType { get; }

    /// <summary>Whether the method returns a task.</summary>
    bool Asynchronous { get; }

    /// <summary>Whether developers must implement the method.</summary>
    bool RequiresImplementation { get; }

    /// <summary>The parameters.</summary>
    IEnumerable<ICodeParameter> Parameters { get; }
}
