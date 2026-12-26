using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Gears.Code;

/// <summary>
/// Rewrites a spec into its canonical form: the one <see cref="CSharpParser"/> reads back from
/// the spec's generated code. Normalizing never changes the generated sources or project, and
/// is idempotent, so two specs are the same design exactly when their normal forms are equal
/// (<see cref="AreEquivalent"/>). Spec → code → spec gives back the normal form.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Names become the identifiers the generator writes (<c>first_name</c> →
/// <c>FirstName</c>, parameters camelCase), and the original name moves to
/// <see cref="CodeProperty.SourceName"/> when <see cref="CodeAssembly.SourceNameAttribute"/>
/// records it. A <c>SourceName</c> nothing uses is dropped.</item>
/// <item>Unqualified references to types the spec declares get their namespace;
/// <see cref="CodeAssembly.RootNamespace"/> and type namespaces equal to the default are dropped.</item>
/// <item>Attribute arguments and parameters are put in the order they are written, with
/// <c>Order</c> renumbered from 0. String literals get type <c>string</c>, enum members are
/// joined with <c> | </c>, <c>typeof</c> types are written qualified, array items drop a type
/// equal to the element type, and expressions get the generator's whitespace.</item>
/// <item><c>Task</c>/<c>Task&lt;T&gt;</c> returns become <see cref="CodeMethod.Asynchronous"/>.</item>
/// <item>Descriptions get the generator's line handling: lines trimmed, outer blank lines dropped.</item>
/// </list>
/// What needs the compiler isn't done here: an unqualified external type such as
/// <c>List&lt;int&gt;</c> gets its namespace only when the parser binds it, which can make a
/// <see cref="CodeAssembly.Usings"/> entry redundant (the parser then drops it).
/// </remarks>
public static class CodeSpecNormalizer
{
    /// <summary>A normalized copy of <paramref name="spec"/>. The original is left unchanged.</summary>
    public static CodeAssembly Normalize(CodeAssembly spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var copy = CodeSpecJson.Deserialize(CodeSpecJson.Serialize(spec)).GetValueOrThrow();
        new Run(copy).Execute();
        return copy;
    }

    /// <summary>Whether two specs generate the same code: their normal forms are equal.</summary>
    public static bool AreEquivalent(CodeAssembly left, CodeAssembly right)
        => Normalize(left).ToJson() == Normalize(right).ToJson();

    /// <summary>Whether <paramref name="type"/> is <c>System.Threading.Tasks.Task</c> or <c>Task&lt;T&gt;</c>, which is how async methods are generated.</summary>
    internal static bool IsTask(CodeTypeRef type)
        => type is { Name: "Task", Namespace: "System.Threading.Tasks", Nullable: false, IsArray: false, TypeArguments.Count: <= 1 };

    private sealed class Run(CodeAssembly assembly)
    {
        private readonly Dictionary<string, List<string>> _declared = CodeGenerationContext.DeclaredNames(assembly)
            .GroupBy(d => d.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(d => d.Namespace).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

        internal void Execute()
        {
            if (assembly.RootNamespace == assembly.Name)
                assembly.RootNamespace = null;
            var root = assembly.GetRootNamespace();
            assembly.Usings = assembly.Usings.Distinct(StringComparer.Ordinal).ToList();
            if (assembly.SourceNameAttribute is not null)
                Type(assembly.SourceNameAttribute);
            Attributes(assembly.Attributes);

            foreach (var type in assembly.GetTypeDefinitions())
            {
                type.Name = Pascal(type.Name);
                if (type.Namespace == root)
                    type.Namespace = null;
                Element(type);
            }

            foreach (var codeInterface in assembly.Interfaces)
            {
                codeInterface.BaseInterfaces.ForEach(Type);
                foreach (var property in codeInterface.Properties)
                    Property(property, inInterface: true);
            }

            foreach (var codeClass in assembly.Classes)
            {
                if (codeClass.BaseClass is not null)
                    Type(codeClass.BaseClass);
                codeClass.BaseInterfaces.ForEach(Type);
                foreach (var property in codeClass.Properties)
                    Property(property, inInterface: false);
                foreach (var constructor in codeClass.Constructors)
                {
                    Element(constructor);
                    Parameters(constructor.Parameters);
                    if (constructor.Initializer is { } initializer)
                        for (var i = 0; i < initializer.Arguments.Count; i++)
                            initializer.Arguments[i] = Expression(initializer.Arguments[i])!;
                }
                foreach (var method in codeClass.Methods)
                    Method(method);
            }

            foreach (var codeEnum in assembly.Enums)
            {
                if (codeEnum.UnderlyingType is not null)
                    Type(codeEnum.UnderlyingType);
                foreach (var member in codeEnum.Members)
                {
                    member.Name = Pascal(member.Name);
                    Element(member);
                }
            }
        }

        private void Element(CodeBase element)
        {
            element.Description = Description(element.Description);
            Attributes(element.Attributes);
        }

        private void Property(CodeProperty property, bool inInterface)
        {
            var original = property.SourceName ?? property.Name;
            property.Name = Pascal(property.Name);
            Element(property);
            Type(property.Type);
            property.DefaultValue = Expression(property.DefaultValue);

            // The source name only matters where the generator writes it.
            var attribute = assembly.SourceNameAttribute;
            property.SourceName = !inInterface && attribute is not null && original != property.Name
                && !property.Attributes.Any(a => a.Type.Name == attribute.Name)
                    ? original
                    : null;
        }

        private void Method(CodeMethod method)
        {
            method.Name = Pascal(method.Name);
            Element(method);
            if (!method.Asynchronous && method.ReturnType is { } returnType && IsTask(returnType))
            {
                method.Asynchronous = true;
                method.ReturnType = returnType.TypeArguments.FirstOrDefault();
            }
            if (method.ReturnType is { IsKeyword: true, Name: "void", Nullable: false })
                method.ReturnType = null;
            if (method.ReturnType is not null)
                Type(method.ReturnType);
            Parameters(method.Parameters);
        }

        private void Parameters(List<CodeParameter> parameters)
        {
            var ordered = parameters.OrderBy(p => p.Order).ToList();
            parameters.Clear();
            parameters.AddRange(ordered);
            for (var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                parameter.Order = i;
                parameter.Name = IdentifierRules.TryToCamelCase(parameter.Name, out var camel) ? camel.TrimStart('@') : parameter.Name;
                parameter.DefaultValue = Expression(parameter.DefaultValue);
                Type(parameter.Type);
                Element(parameter);
            }
        }

        private void Attributes(List<CodeAttribute> attributes)
        {
            foreach (var attribute in attributes)
            {
                Type(attribute.Type);
                // The order the generator writes them in: positional, then name:, then Name =.
                var ordered = attribute.Arguments
                    .OrderBy(a => a.ArgumentFormat switch { CodeArgumentFormat.ValueLiteral => 0, CodeArgumentFormat.NameColon => 1, _ => 2 })
                    .ThenBy(a => a.Order)
                    .ToList();
                attribute.Arguments = ordered;
                for (var i = 0; i < ordered.Count; i++)
                {
                    ordered[i].Order = i;
                    Argument(ordered[i], elementType: null);
                }
            }
        }

        private void Argument(CodeArgument argument, CodeTypeRef? elementType)
        {
            if (argument.Type is not null)
                Type(argument.Type);
            switch (argument.Kind)
            {
                case CodeArgumentKind.Literal when argument.Value is not null:
                    if (argument.Type is null && elementType is null)
                        argument.Type = CodeTypeRef.String;
                    if ((argument.Type ?? elementType) is { IsKeyword: true, Name: "bool" } && bool.TryParse(argument.Value, out var flag))
                        argument.Value = flag ? "true" : "false";
                    break;
                case CodeArgumentKind.Enum when argument.Value is not null:
                    argument.Value = string.Join(" | ", argument.Value.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                case CodeArgumentKind.TypeOf when CodeTypeRef.TryParse(argument.Value, out var typeOf):
                    Type(typeOf);
                    argument.Value = typeOf.ToString(qualified: true);
                    break;
                case CodeArgumentKind.Expression or CodeArgumentKind.NameOf:
                    argument.Value = Expression(argument.Value);
                    break;
                case CodeArgumentKind.Array when argument.Items is not null:
                    foreach (var item in argument.Items)
                    {
                        Argument(item, argument.Type);
                        if (item.Type is not null && item.Type == argument.Type)
                            item.Type = null;
                    }
                    break;
            }
        }

        /// <summary>Gives unqualified references to declared types their namespace, throughout <paramref name="type"/>.</summary>
        private void Type(CodeTypeRef type)
        {
            foreach (var reference in type.SelfAndDescendants())
            {
                if (reference is { Namespace: null, IsKeyword: false, IsArray: false, Name: { } name }
                    && _declared.TryGetValue(name, out var namespaces) && namespaces.Count == 1)
                    reference.Namespace = namespaces[0];
            }
        }

        private static string Pascal(string name)
            => IdentifierRules.TryToPascalCase(name, out var identifier) ? identifier.TrimStart('@') : name;

        /// <summary>An expression with the generator's whitespace, or as given when it doesn't parse (the validator reports that).</summary>
        private static string? Expression(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;
            var expression = SyntaxFactory.ParseExpression(text);
            return expression.ContainsDiagnostics || expression.FullSpan.Length != text.Length
                ? text
                : expression.NormalizeWhitespace().ToFullString();
        }

        private static string? Description(string? description)
        {
            if (description is null)
                return null;
            var lines = description.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();
            while (lines.Count > 0 && lines[0].Length == 0)
                lines.RemoveAt(0);
            while (lines.Count > 0 && lines[^1].Length == 0)
                lines.RemoveAt(lines.Count - 1);
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }
}
