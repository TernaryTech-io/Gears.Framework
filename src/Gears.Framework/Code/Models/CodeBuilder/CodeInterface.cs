namespace Gears.Code;

/// <summary>
/// A generated interface, e.g. <c>IPerson : IEntity</c>. Interfaces can extend any number of
/// <see cref="CodeStructuredType.BaseInterfaces"/>.
/// </summary>
public class CodeInterface : CodeStructuredType, ICodeInterface
{
    /// <summary>Creates an interface named <paramref name="name"/>.</summary>
    public static CodeInterface Create(string name, CodeAssembly? assembly = null)
        => Create(c =>
        {
            c.Name = name;
            if (assembly != null)
                c.Assembly = assembly;
        });

    /// <summary>Creates and configures an interface.</summary>
    public static CodeInterface Create(Action<CodeInterface> codeAction)
    {
        var codeInterface = new CodeInterface();
        codeAction(codeInterface);
        return codeInterface;
    }
}

/// <summary>An interface declared by the spec.</summary>
public interface ICodeInterface : ICodeStructuredType
{
}
