using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging;

namespace Gears.Code;

/// <summary>Which source files <see cref="CSharpParser"/> turns into the spec.</summary>
public enum CodeParseScope
{
    /// <summary><see cref="Generated"/> when any file carries the <see cref="GeneratedFile.Marker"/>, else <see cref="All"/>.</summary>
    Auto,
    /// <summary>Only files Gears.Framework generated. Developers' partial files are compiled, so types resolve, but their members aren't absorbed.</summary>
    Generated,
    /// <summary>Every file, e.g. to import a hand-written project. Partial declarations are merged.</summary>
    All
}

/// <summary>How <see cref="CSharpParser"/> reads code into a spec.</summary>
public sealed class CodeParseOptions
{
    /// <summary>Which files become the spec.</summary>
    public CodeParseScope Scope { get; set; } = CodeParseScope.Auto;

    /// <summary>
    /// The spec's <see cref="CodeAssembly.SourceNameAttribute"/>. A property carrying it with a
    /// single string argument that differs from the property name gets
    /// <see cref="CodeProperty.SourceName"/> instead of the attribute, since the generator adds
    /// the attribute back. Matched by name with or without the <c>Attribute</c> suffix.
    /// </summary>
    public CodeTypeRef? SourceNameAttribute { get; set; }

    /// <summary>
    /// Where the project's references are looked up, so types bind to their namespaces. Relative
    /// paths resolve against the project's folder unless <see cref="CodeReferenceOptions.BaseDirectory"/>
    /// is set. References that can't be found are warnings: their types are kept as written.
    /// </summary>
    public CodeReferenceOptions References { get; set; } = new();

    /// <summary>The framework to bind against. Defaults like <see cref="CodeCompileOptions.TargetFramework"/>.</summary>
    public string? TargetFramework { get; set; }

    /// <summary>Logs parsing: a Debug summary and each diagnostic at Debug.</summary>
    public ILogger? Logger { get; set; }
}

/// <summary>
/// Reads C# code back into a spec, the reverse of <see cref="CSharpGenerator"/>: a project on
/// disk (<see cref="ParseProject"/>), generated code in memory, or loose source files.
/// <list type="bullet">
/// <item>The sources are compiled (with the project's resolved references) and read through the
/// semantic model, so types get their namespaces, attribute arguments their kinds, and nullable
/// annotations survive. Types that don't resolve are kept as written, with a warning.</item>
/// <item>What the generator adds is taken back out: <c>[GeneratedCode("Gears.Framework")]</c>,
/// <c>[Flags]</c> (to <see cref="CodeEnum.Flags"/>), the source-name attribute (to
/// <see cref="CodeProperty.SourceName"/>), <c>Task</c> returns (to
/// <see cref="CodeMethod.Asynchronous"/>) and constructor bodies.</item>
/// <item>What a spec can't express (fields, method bodies, structs, generic types, non-public
/// members, ...) is skipped with a <c>TC4xxx</c> warning that points at the code, never lost
/// silently.</item>
/// </list>
/// The spec isn't validated; call <see cref="SpecValidator.Validate"/> for that.
/// </summary>
public static partial class CSharpParser
{
    [GeneratedRegex(@"^[ \t]*///[ \t]?", RegexOptions.Multiline)]
    private static partial Regex DocExterior();

    [GeneratedRegex(@"^I[A-Z]")]
    private static partial Regex InterfaceName();

    /// <summary>Reads the project at <paramref name="projectPath"/> and every source file it compiles.</summary>
    public static CodeResult<CodeAssembly> ParseProject(string projectPath, CodeParseOptions? options = null)
    {
        options ??= new CodeParseOptions();
        var start = Stopwatch.GetTimestamp();
        var read = CsprojReader.Read(projectPath);
        if (read.Value is not { } project)
            return Logged(read.Diagnostics.ToList(), null, options, start, Path.GetFileNameWithoutExtension(projectPath), 0);

        List<CodeDiagnostic> diagnostics = [.. read.Diagnostics];
        List<CodeSourceFile> sources = [];
        foreach (var relative in project.SourceFiles)
        {
            var full = Path.Combine(project.Directory, relative);
            try
            {
                sources.Add(new CodeSourceFile(full, File.ReadAllText(full)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.SourceError, CodeDiagnosticSeverity.Warning,
                    $"'{relative}' can't be read, so it was skipped: {e.Message}") { FilePath = full });
            }
        }
        return Parse(sources, project, options, diagnostics, start);
    }

    /// <summary>
    /// Reads generated code back into a spec: its sources, with the scaffolds compiled alongside,
    /// and its project file (when generated) for the name, version, frameworks and references.
    /// </summary>
    public static CodeResult<CodeAssembly> Parse(GeneratedCode code, CodeParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        var start = Stopwatch.GetTimestamp();
        List<CodeDiagnostic> diagnostics = [];
        CodeProject? project = null;
        if (code.Project is { } projectFile)
        {
            var read = CsprojReader.Parse(projectFile.Content, projectFile.Path);
            diagnostics.AddRange(read.Diagnostics);
            project = read.Value;
        }
        var sources = code.Sources.Concat(code.Scaffolds).Select(f => new CodeSourceFile(f.Path, f.Content));
        return Parse(sources, project, options ?? new CodeParseOptions(), diagnostics, start);
    }

    /// <summary>
    /// Reads source files into a spec. <paramref name="project"/> supplies the header (name,
    /// version, frameworks, references); without one, the name is the types' common namespace.
    /// </summary>
    public static CodeResult<CodeAssembly> Parse(IEnumerable<CodeSourceFile> sources, CodeProject? project = null, CodeParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return Parse(sources, project, options ?? new CodeParseOptions(), [], Stopwatch.GetTimestamp());
    }

    private static CodeResult<CodeAssembly> Parse(IEnumerable<CodeSourceFile> sources, CodeProject? project, CodeParseOptions options, List<CodeDiagnostic> diagnostics, long start)
    {
        var run = new Run(options, diagnostics);
        var assembly = run.Execute(sources.ToList(), project);
        return Logged(diagnostics, assembly, options, start, assembly.Name, assembly.GetTypeDefinitions().Count());
    }

    private static CodeResult<CodeAssembly> Logged(List<CodeDiagnostic> diagnostics, CodeAssembly? assembly, CodeParseOptions options, long start, string name, int types)
    {
        var result = new CodeResult<CodeAssembly>(diagnostics.Any(d => d.Severity == CodeDiagnosticSeverity.Error) ? null : assembly, diagnostics);
        var logger = options.Logger.OrNull();
        logger.LogDiagnostics(diagnostics);
        logger.LogStage(CodeDiagnosticStage.Parse, name, result, start, $"{types} type(s)");
        return result;
    }

    /// <summary>A Roslyn type as a spec type reference. The type must not contain error types.</summary>
    internal static CodeTypeRef FromSymbol(ITypeSymbol type)
    {
        CodeTypeRef result;
        switch (type)
        {
            case IArrayTypeSymbol array:
                result = CodeTypeRef.ArrayOf(FromSymbol(array.ElementType), array.Rank);
                break;
            case INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable:
                result = FromSymbol(nullable.TypeArguments[0]);
                result.Nullable = true;
                return result;
            case ITypeParameterSymbol parameter:
                result = new CodeTypeRef(parameter.Name);
                break;
            case INamedTypeSymbol named when Keyword(named) is { } keyword:
                result = new CodeTypeRef(keyword);
                break;
            case INamedTypeSymbol { IsTupleType: true } tuple:
                result = new CodeTypeRef("ValueTuple", "System", tuple.TupleElements.Select(e => FromSymbol(e.Type)).ToArray());
                break;
            case INamedTypeSymbol named:
                result = new CodeTypeRef(NestedName(named), NamespaceOf(named), named.TypeArguments.Select(FromSymbol).ToArray());
                break;
            default:
                result = new CodeTypeRef(type.ToDisplayString());
                break;
        }
        if (type.NullableAnnotation == NullableAnnotation.Annotated && !type.IsValueType)
            result.Nullable = true;
        return result;
    }

    private static string? Keyword(INamedTypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Boolean => "bool",
        SpecialType.System_Byte => "byte",
        SpecialType.System_SByte => "sbyte",
        SpecialType.System_Char => "char",
        SpecialType.System_Decimal => "decimal",
        SpecialType.System_Double => "double",
        SpecialType.System_Single => "float",
        SpecialType.System_Int16 => "short",
        SpecialType.System_UInt16 => "ushort",
        SpecialType.System_Int32 => "int",
        SpecialType.System_UInt32 => "uint",
        SpecialType.System_Int64 => "long",
        SpecialType.System_UInt64 => "ulong",
        SpecialType.System_IntPtr when type.IsNativeIntegerType => "nint",
        SpecialType.System_UIntPtr when type.IsNativeIntegerType => "nuint",
        SpecialType.System_Object => "object",
        SpecialType.System_String => "string",
        SpecialType.System_Void => "void",
        _ => null
    };

    private static string NestedName(INamedTypeSymbol type)
    {
        var name = type.Name;
        for (var containing = type.ContainingType; containing is not null; containing = containing.ContainingType)
            name = $"{containing.Name}.{name}";
        return name;
    }

    private static string? NamespaceOf(ISymbol symbol)
        => symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;

    private static bool ContainsError(ITypeSymbol? type) => type switch
    {
        null => true,
        { TypeKind: TypeKind.Error } => true,
        IArrayTypeSymbol array => ContainsError(array.ElementType),
        INamedTypeSymbol named => named.TypeArguments.Any(ContainsError),
        _ => false
    };

    /// <summary>
    /// The <c>&lt;summary&gt;</c> of a declaration's doc comment, as the generator writes
    /// <see cref="CodeBase.Description"/>: unescaped, each line trimmed, outer blank lines dropped.
    /// </summary>
    internal static string? Description(SyntaxNode declaration)
    {
        var summary = declaration.GetLeadingTrivia()
            .Select(t => t.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .SelectMany(d => d.Content.OfType<XmlElementSyntax>())
            .FirstOrDefault(e => e.StartTag.Name.LocalName.ValueText == "summary");
        if (summary is null)
            return null;

        var text = DocExterior().Replace(string.Concat(summary.Content.Select(c => c.ToFullString())), string.Empty);
        try
        {
            var element = XElement.Parse($"<summary>{text}</summary>", LoadOptions.PreserveWhitespace);
            text = string.Concat(element.Nodes().Select(n => n is XText t ? t.Value : n.ToString()));
        }
        catch (XmlException)
        {
            // Keep the raw text: malformed XML in a hand-written comment.
        }

        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();
        while (lines.Count > 0 && lines[0].Length == 0)
            lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private sealed class Run(CodeParseOptions options, List<CodeDiagnostic> diagnostics)
    {
        private readonly HashSet<string> _reportedUnresolved = new(StringComparer.Ordinal);
        private readonly HashSet<SyntaxTree> _needUsings = [];
        private readonly List<(CodeTypeDefinition Type, SyntaxTree Tree)> _typeTrees = [];
        private CSharpCompilation _compilation = null!;
        private CodeAssembly _assembly = null!;
        private string _rootNamespace = string.Empty;

        internal CodeAssembly Execute(List<CodeSourceFile> sources, CodeProject? project)
        {
            _assembly = CopyHeader(project?.Assembly);
            var targetFramework = options.TargetFramework ?? CodeCompiler.PickTargetFramework(_assembly);
            if (!CodeReferenceResolver.TryParseTargetFramework(targetFramework, out var version, out _))
            {
                // netstandard and friends can't be compiled in memory; bind against this runtime instead.
                targetFramework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
                CodeReferenceResolver.TryParseTargetFramework(targetFramework, out version, out _);
            }

            var parseOptions = CSharpParseOptions.Default
                .WithLanguageVersion(CodeCompiler.LanguageVersionFor(version))
                .WithDocumentationMode(DocumentationMode.Parse);
            var trees = sources.Select(s => CSharpSyntaxTree.ParseText(s.Content, parseOptions, s.Path, Encoding.UTF8)).ToList();
            foreach (var tree in trees)
                ReportSyntaxErrors(tree);

            var generated = trees.Where((_, i) => GeneratedFile.IsGenerated(sources[i].Content)).ToList();
            var absorbed = options.Scope switch
            {
                CodeParseScope.Generated => generated,
                CodeParseScope.All => trees,
                _ => generated.Count > 0 ? generated : trees
            };
            if (generated.Count == 0 && trees.Count > 0 && options.Scope != CodeParseScope.All)
                diagnostics.Add(options.Scope == CodeParseScope.Generated
                    ? new CodeDiagnostic(CodeDiagnosticIds.NoGeneratedFiles, CodeDiagnosticSeverity.Warning, "No source file was generated by Gears.Framework, so the spec has no types. Use CodeParseScope.All to read hand-written code.")
                    : new CodeDiagnostic(CodeDiagnosticIds.NoGeneratedFiles, CodeDiagnosticSeverity.Info, "No source file was generated by Gears.Framework, so every file was read as the spec."));

            List<SyntaxTree> all = [.. trees];
            var globalUsings = (project?.ImplicitUsings ?? true ? CodeCompiler.ImplicitUsings : []).Concat(project?.GlobalUsings ?? []).Distinct().ToList();
            if (globalUsings.Count > 0)
                all.Add(CSharpSyntaxTree.ParseText(string.Concat(globalUsings.Select(u => $"global using global::{u};\n")), parseOptions, "GlobalUsings.g.cs", Encoding.UTF8));

            var referenceOptions = project is null ? options.References : options.References.WithDefaultBaseDirectory(project.Directory);
            var (references, resolution) = new CodeReferenceResolver(referenceOptions, options.Logger).ResolveCore(_assembly, targetFramework);
            // Missing references only cost namespaces on the types they define, so they're warnings here.
            diagnostics.AddRange(resolution.Select(d => d.Severity == CodeDiagnosticSeverity.Error ? d with { Severity = CodeDiagnosticSeverity.Warning } : d));

            _compilation = CSharpCompilation.Create(
                _assembly.Name.Length > 0 ? _assembly.Name : "Parsed",
                all,
                references?.ToMetadataReferences() ?? [],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: project is null || project.Nullable ? NullableContextOptions.Enable : NullableContextOptions.Disable));

            var groups = Declarations(absorbed);
            if (project is null)
                InferName(groups.Select(g => g.Symbol));
            _rootNamespace = _assembly.GetRootNamespace();

            foreach (var tree in absorbed)
                ReadAssemblyAttributes(tree);
            foreach (var (symbol, declarations) in groups)
                ReadType(symbol, declarations);

            foreach (var tree in _needUsings)
                foreach (var name in FileUsings(tree))
                    if (!_assembly.Usings.Contains(name))
                        _assembly.Usings.Add(name);

            _assembly.SourceNameAttribute = options.SourceNameAttribute?.Clone();
            _assembly.Link();
            RecoverUsings(generated);
            return _assembly;
        }

        /// <summary>
        /// <see cref="CodeAssembly.Usings"/> are written into every generated file next to the
        /// usings the types need, so they are the usings a generated file has beyond those.
        /// </summary>
        private void RecoverUsings(List<SyntaxTree> generated)
        {
            var context = CodeGenerationContext.For(_assembly);
            foreach (var (type, tree) in _typeTrees.Where(t => generated.Contains(t.Tree)))
            {
                HashSet<string> expected;
                try
                {
                    expected = [.. CSharpGenerator.UsingsFor(_assembly, context, type)];
                }
                catch (CodeSpecException)
                {
                    continue; // A name the validator will report.
                }
                foreach (var name in FileUsings(tree).Where(n => !expected.Contains(n) && !_assembly.Usings.Contains(n)))
                    _assembly.Usings.Add(name);
            }
        }

        private static CodeAssembly CopyHeader(CodeAssembly? header)
            => header is null
                ? new CodeAssembly()
                : new CodeAssembly
                {
                    Name = header.Name,
                    RootNamespace = header.RootNamespace,
                    Major = header.Major,
                    Minor = header.Minor,
                    Patch = header.Patch,
                    Released = header.Released,
                    TargetFrameworks = [.. header.TargetFrameworks],
                    Usings = [.. header.Usings],
                    References = [.. header.References]
                };

        /// <summary>Without a project, the name is the namespace every type shares (or is under), else the first type's.</summary>
        private void InferName(IEnumerable<INamedTypeSymbol> types)
        {
            var namespaces = types.Select(NamespaceOf).OfType<string>().Distinct().ToList();
            _assembly.Name = namespaces
                .OrderBy(n => n.Length)
                .FirstOrDefault(candidate => namespaces.All(n => n == candidate || n.StartsWith(candidate + ".", StringComparison.Ordinal)))
                ?? namespaces.FirstOrDefault()
                ?? "Parsed";
        }

        private SemanticModel Model(SyntaxNode node) => _compilation.GetSemanticModel(node.SyntaxTree);

        #region Diagnostics
        private void Report(string id, string message, SyntaxNode? at, string? specPath, CodeDiagnosticSeverity severity = CodeDiagnosticSeverity.Warning)
            => Report(id, message, at?.GetLocation(), specPath, severity);

        private void Report(string id, string message, Location? at, string? specPath, CodeDiagnosticSeverity severity = CodeDiagnosticSeverity.Warning)
        {
            var diagnostic = new CodeDiagnostic(id, severity, message, specPath);
            if (at is { IsInSource: true })
            {
                var span = at.GetLineSpan();
                diagnostic = diagnostic with { FilePath = span.Path, Line = span.StartLinePosition.Line + 1, Column = span.StartLinePosition.Character + 1 };
            }
            diagnostics.Add(diagnostic);
        }

        private void ReportSyntaxErrors(SyntaxTree tree)
        {
            var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            if (errors.Count > 0)
                Report(CodeDiagnosticIds.SourceError,
                    $"'{tree.FilePath}' has {errors.Count} syntax error(s), so parts of it may be missing. The first: {errors[0].GetMessage(CultureInfo.InvariantCulture)}",
                    errors[0].Location, null);
        }

        private void CheckName(string name, string expected, SyntaxToken identifier, string what, string? specPath)
        {
            if (name != expected)
                Report(CodeDiagnosticIds.NameChanged, $"The {what} '{name}' will be generated as '{expected}'.", identifier.GetLocation(), specPath);
        }

        private string Pascal(string name, SyntaxToken identifier, string what, string? specPath)
        {
            if (IdentifierRules.TryToPascalCase(name, out var expected))
            {
                CheckName(name, expected.TrimStart('@'), identifier, what, specPath);
                return name;
            }
            Report(CodeDiagnosticIds.NameChanged, $"The {what} '{name}' can't be generated as an identifier.", identifier.GetLocation(), specPath);
            return name;
        }
        #endregion

        #region Types
        private List<(INamedTypeSymbol Symbol, List<BaseTypeDeclarationSyntax> Declarations)> Declarations(IEnumerable<SyntaxTree> trees)
        {
            List<(INamedTypeSymbol Symbol, List<BaseTypeDeclarationSyntax> Declarations)> groups = [];
            foreach (var tree in trees)
            {
                foreach (var member in TopLevel(tree.GetRoot()))
                {
                    if (member is GlobalStatementSyntax)
                    {
                        Report(CodeDiagnosticIds.UnsupportedMember, "Top-level statements can't be expressed in a spec and were skipped.", member, null);
                        continue;
                    }
                    if (member is DelegateDeclarationSyntax @delegate)
                    {
                        Report(CodeDiagnosticIds.UnsupportedType, $"Delegate '{@delegate.Identifier.ValueText}' can't be expressed in a spec and was skipped.", @delegate.Identifier.GetLocation(), null);
                        continue;
                    }
                    if (member is not BaseTypeDeclarationSyntax declaration || Model(declaration).GetDeclaredSymbol(declaration) is not INamedTypeSymbol symbol)
                        continue;
                    if (Unsupported(declaration, symbol) is { } reason)
                    {
                        Report(CodeDiagnosticIds.UnsupportedType, $"{reason}, so it was skipped.", declaration.Identifier.GetLocation(), null);
                        continue;
                    }

                    var index = groups.FindIndex(g => SymbolEqualityComparer.Default.Equals(g.Symbol, symbol));
                    if (index < 0)
                        groups.Add((symbol, [declaration]));
                    else
                        groups[index].Declarations.Add(declaration);
                }
            }
            return groups;
        }

        private static IEnumerable<MemberDeclarationSyntax> TopLevel(SyntaxNode node) => node switch
        {
            CompilationUnitSyntax unit => unit.Members.SelectMany(TopLevel),
            BaseNamespaceDeclarationSyntax ns => ns.Members.SelectMany(TopLevel),
            MemberDeclarationSyntax member => [member],
            _ => []
        };

        private static string? Unsupported(BaseTypeDeclarationSyntax declaration, INamedTypeSymbol symbol)
        {
            var name = declaration.Identifier.ValueText;
            return declaration switch
            {
                RecordDeclarationSyntax => $"Record '{name}' can't be expressed in a spec",
                StructDeclarationSyntax => $"Struct '{name}' can't be expressed in a spec",
                TypeDeclarationSyntax { TypeParameterList: not null } => $"Generic type '{name}' can't be expressed in a spec",
                _ when symbol.ContainingNamespace.IsGlobalNamespace => $"'{name}' is in the global namespace, which a spec can't express",
                _ => null
            };
        }

        private void ReadType(INamedTypeSymbol symbol, List<BaseTypeDeclarationSyntax> declarations)
        {
            var first = declarations[0];
            if (symbol.DeclaredAccessibility != Accessibility.Public)
                Report(CodeDiagnosticIds.AccessibilityChanged, $"'{symbol.Name}' is {symbol.DeclaredAccessibility.ToString().ToLowerInvariant()}; it will be generated public.", first.Identifier.GetLocation(), null);

            var ns = NamespaceOf(symbol);
            var description = declarations.Select(Description).FirstOrDefault(d => d is not null);
            switch (first)
            {
                case EnumDeclarationSyntax enumDeclaration:
                {
                    var path = $"Enums[{_assembly.Enums.Count}]";
                    var codeEnum = new CodeEnum { Name = Pascal(symbol.Name, first.Identifier, "enum", path), Namespace = ns == _rootNamespace ? null : ns, Description = description };
                    _assembly.Enums.Add(codeEnum);
                    _typeTrees.Add((codeEnum, first.SyntaxTree));
                    ReadEnum(codeEnum, enumDeclaration, path);
                    break;
                }
                case InterfaceDeclarationSyntax:
                {
                    var path = $"Interfaces[{_assembly.Interfaces.Count}]";
                    var codeInterface = new CodeInterface { Name = Pascal(symbol.Name, first.Identifier, "interface", path), Namespace = ns == _rootNamespace ? null : ns, Description = description };
                    _assembly.Interfaces.Add(codeInterface);
                    _typeTrees.Add((codeInterface, first.SyntaxTree));
                    foreach (var declaration in declarations.Cast<InterfaceDeclarationSyntax>())
                        ReadInterfaceDeclaration(codeInterface, declaration, path);
                    break;
                }
                case ClassDeclarationSyntax:
                {
                    var path = $"Classes[{_assembly.Classes.Count}]";
                    var codeClass = new CodeClass { Name = Pascal(symbol.Name, first.Identifier, "class", path), Namespace = ns == _rootNamespace ? null : ns, Description = description, Modifiers = CodeClassModifiers.None };
                    _assembly.Classes.Add(codeClass);
                    _typeTrees.Add((codeClass, first.SyntaxTree));
                    foreach (var declaration in declarations.Cast<ClassDeclarationSyntax>())
                        ReadClassDeclaration(codeClass, declaration, path);
                    break;
                }
            }
        }

        private void ReadClassDeclaration(CodeClass codeClass, ClassDeclarationSyntax declaration, string path)
        {
            foreach (var modifier in declaration.Modifiers)
            {
                codeClass.Modifiers |= modifier.Kind() switch
                {
                    SyntaxKind.PartialKeyword => CodeClassModifiers.Partial,
                    SyntaxKind.AbstractKeyword => CodeClassModifiers.Abstract,
                    SyntaxKind.SealedKeyword => CodeClassModifiers.Sealed,
                    SyntaxKind.StaticKeyword => CodeClassModifiers.Static,
                    _ => CodeClassModifiers.None
                };
            }
            codeClass.Attributes.AddRange(TypeAttributes(declaration.AttributeLists, $"{path}.Attributes", codeClass.Attributes.Count));

            foreach (var baseType in declaration.BaseList?.Types ?? default)
            {
                var symbol = Model(baseType).GetTypeInfo(baseType.Type).Type;
                var isInterface = symbol is { TypeKind: TypeKind.Interface }
                    || (ContainsError(symbol) && (codeClass.BaseClass is not null || codeClass.BaseInterfaces.Count > 0 || InterfaceName().IsMatch(LastName(baseType.Type))));
                if (isInterface)
                    codeClass.AddBaseInterface(TypeRef(baseType.Type, symbol, $"{path}.BaseInterfaces[{codeClass.BaseInterfaces.Count}]"));
                else if (symbol is not { SpecialType: SpecialType.System_Object })
                    codeClass.BaseClass = TypeRef(baseType.Type, symbol, $"{path}.BaseClass");
            }

            foreach (var member in declaration.Members)
            {
                switch (member)
                {
                    case PropertyDeclarationSyntax property:
                        if (ReadProperty(property, codeClass, inInterface: false, $"{path}.Properties[{codeClass.Properties.Count}]", path) is { } read)
                            codeClass.Properties.Add(read);
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        if (ReadConstructor(constructor, $"{path}.Constructors[{codeClass.Constructors.Count}]", path) is { } ctor)
                            codeClass.Constructors.Add(ctor);
                        break;
                    case MethodDeclarationSyntax method:
                        if (ReadMethod(method, $"{path}.Methods[{codeClass.Methods.Count}]", path) is { } read2)
                            codeClass.Methods.Add(read2);
                        break;
                    default:
                        SkipMember(member, codeClass.Name, path);
                        break;
                }
            }
        }

        private void ReadInterfaceDeclaration(CodeInterface codeInterface, InterfaceDeclarationSyntax declaration, string path)
        {
            codeInterface.Attributes.AddRange(TypeAttributes(declaration.AttributeLists, $"{path}.Attributes", codeInterface.Attributes.Count));
            foreach (var baseType in declaration.BaseList?.Types ?? default)
                codeInterface.AddBaseInterface(TypeRef(baseType.Type, null, $"{path}.BaseInterfaces[{codeInterface.BaseInterfaces.Count}]"));

            foreach (var member in declaration.Members)
            {
                if (member is PropertyDeclarationSyntax property)
                {
                    if (ReadProperty(property, codeInterface, inInterface: true, $"{path}.Properties[{codeInterface.Properties.Count}]", path) is { } read)
                        codeInterface.Properties.Add(read);
                }
                else if (member is MethodDeclarationSyntax method)
                {
                    Report(CodeDiagnosticIds.UnsupportedMember, $"Method '{codeInterface.Name}.{method.Identifier.ValueText}' was skipped: spec interfaces have only properties.", method.Identifier.GetLocation(), path);
                }
                else
                {
                    SkipMember(member, codeInterface.Name, path);
                }
            }
        }

        private void ReadEnum(CodeEnum codeEnum, EnumDeclarationSyntax declaration, string path)
        {
            foreach (var attribute in Attributes(declaration.AttributeLists, $"{path}.Attributes", codeEnum.Attributes.Count, "type"))
            {
                if (IsAttribute(attribute.Type, "System", "Flags"))
                    codeEnum.Flags = true;
                else if (!IsOwnGeneratedCode(attribute))
                    codeEnum.Attributes.Add(attribute);
            }

            if (declaration.BaseList?.Types.FirstOrDefault() is { } underlying)
                codeEnum.UnderlyingType = TypeRef(underlying.Type, null, $"{path}.UnderlyingType");

            foreach (var member in declaration.Members)
            {
                var memberPath = $"{path}.Members[{codeEnum.Members.Count}]";
                var codeMember = new CodeEnumMember
                {
                    Name = Pascal(member.Identifier.ValueText, member.Identifier, "enum member", memberPath),
                    Description = Description(member)
                };
                codeMember.Attributes.AddRange(Attributes(member.AttributeLists, $"{memberPath}.Attributes", 0, null));
                if (member.EqualsValue is not null && Model(member).GetDeclaredSymbol(member) is IFieldSymbol { HasConstantValue: true } field)
                {
                    try
                    {
                        codeMember.Value = Convert.ToInt64(field.ConstantValue, CultureInfo.InvariantCulture);
                    }
                    catch (OverflowException)
                    {
                        Report(CodeDiagnosticIds.UnsupportedMember, $"The value of '{codeEnum.Name}.{codeMember.Name}' doesn't fit in a long, so it was dropped.", member, memberPath);
                    }
                }
                codeEnum.Members.Add(codeMember);
            }
        }

        private static string LastName(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax qualified => LastName(qualified.Right),
            AliasQualifiedNameSyntax alias => LastName(alias.Name),
            GenericNameSyntax generic => generic.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => type.ToString()
        };
        #endregion

        #region Members
        private void SkipMember(MemberDeclarationSyntax member, string owner, string ownerPath)
        {
            var (what, location) = member switch
            {
                FieldDeclarationSyntax field => ($"Field '{owner}.{string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.ValueText))}'", field.Declaration.GetLocation()),
                EventFieldDeclarationSyntax field => ($"Event '{owner}.{string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.ValueText))}'", field.Declaration.GetLocation()),
                EventDeclarationSyntax @event => ($"Event '{owner}.{@event.Identifier.ValueText}'", @event.Identifier.GetLocation()),
                IndexerDeclarationSyntax indexer => ($"The indexer of '{owner}'", indexer.ThisKeyword.GetLocation()),
                OperatorDeclarationSyntax op => ($"Operator {op.OperatorToken.ValueText} of '{owner}'", op.OperatorToken.GetLocation()),
                ConversionOperatorDeclarationSyntax conversion => ($"A conversion operator of '{owner}'", conversion.Type.GetLocation()),
                DestructorDeclarationSyntax destructor => ($"The finalizer of '{owner}'", destructor.Identifier.GetLocation()),
                BaseTypeDeclarationSyntax nested => ($"Nested type '{owner}.{nested.Identifier.ValueText}'", nested.Identifier.GetLocation()),
                DelegateDeclarationSyntax nested => ($"Nested delegate '{owner}.{nested.Identifier.ValueText}'", nested.Identifier.GetLocation()),
                _ => ($"A {member.Kind()} in '{owner}'", member.GetLocation())
            };
            var id = member is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax ? CodeDiagnosticIds.UnsupportedType : CodeDiagnosticIds.UnsupportedMember;
            Report(id, $"{what} can't be expressed in a spec and was skipped.", location, ownerPath);
        }

        private CodeProperty? ReadProperty(PropertyDeclarationSyntax syntax, CodeStructuredType owner, bool inInterface, string path, string ownerPath)
        {
            var symbol = Model(syntax).GetDeclaredSymbol(syntax)!;
            var accessors = syntax.AccessorList?.Accessors ?? default;
            var problem =
                symbol.DeclaredAccessibility != Accessibility.Public ? "isn't public"
                : symbol.IsStatic ? "is static"
                : syntax.ExplicitInterfaceSpecifier is not null ? "is an explicit interface implementation"
                : syntax.Modifiers.FirstOrDefault(m => !m.IsKind(SyntaxKind.PublicKeyword) && !m.IsKind(SyntaxKind.RequiredKeyword)) is { RawKind: not 0 } modifier ? $"is {modifier.ValueText}"
                : syntax.ExpressionBody is not null || accessors.Any(a => a.Body is not null || a.ExpressionBody is not null) ? "has accessor bodies"
                : accessors.Any(a => a.Modifiers.Count > 0) ? "has accessor modifiers"
                : !accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ? "has no get accessor"
                : null;
            if (problem is not null)
            {
                Report(CodeDiagnosticIds.UnsupportedMember, $"Property '{owner.Name}.{syntax.Identifier.ValueText}' {problem}, so it was skipped.", syntax.Identifier.GetLocation(), ownerPath);
                return null;
            }

            var property = new CodeProperty
            {
                Name = Pascal(syntax.Identifier.ValueText, syntax.Identifier, "property", path),
                Type = TypeRef(syntax.Type, symbol.Type, $"{path}.Type"),
                Required = symbol.IsRequired,
                Accessors = accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) ? CodePropertyAccessors.GetSet
                    : accessors.Any(a => a.IsKind(SyntaxKind.InitAccessorDeclaration)) ? CodePropertyAccessors.GetInit
                    : CodePropertyAccessors.GetOnly,
                DefaultValue = syntax.Initializer?.Value.ToString(),
                Description = Description(syntax)
            };
            var attributes = Attributes(syntax.AttributeLists, $"{path}.Attributes", 0, "property");
            if (!inInterface && SourceName(attributes, property.Name) is { } source)
            {
                property.SourceName = source.Value;
                attributes.Remove(source.Attribute);
            }
            property.Attributes.AddRange(attributes);
            return property;
        }

        /// <summary>The source-name attribute the generator would add back, and its value, if the property carries it.</summary>
        private (CodeAttribute Attribute, string Value)? SourceName(List<CodeAttribute> attributes, string name)
        {
            if (options.SourceNameAttribute is not { } sourceName)
                return null;
            foreach (var attribute in attributes)
            {
                if (IsAttribute(attribute.Type, sourceName.Namespace, sourceName.Name!)
                    && attribute.Arguments is [{ ArgumentFormat: CodeArgumentFormat.ValueLiteral, Kind: CodeArgumentKind.Literal, Value: { } value } argument]
                    && (argument.Type is null || argument.Type is { IsKeyword: true, Name: "string" })
                    && value != name)
                    return (attribute, value);
            }
            return null;
        }

        private CodeConstructor? ReadConstructor(ConstructorDeclarationSyntax syntax, string path, string ownerPath)
        {
            var symbol = Model(syntax).GetDeclaredSymbol(syntax)!;
            var owner = syntax.Identifier.ValueText;
            var parameterNames = syntax.ParameterList.Parameters.Select(p => p.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            var initializer = syntax.Initializer is { } init
                ? new CodeConstructorInitializer
                {
                    Kind = init.IsKind(SyntaxKind.ThisConstructorInitializer) ? CodeConstructorInitializerKind.This : CodeConstructorInitializerKind.Base,
                    Arguments = init.ArgumentList.Arguments.Select(a => a.ToString()).ToList()
                }
                : null;
            var passed = initializer?.Arguments.SelectMany(CodeConstructorInitializer.ReferencedIdentifiers)
                .Where(parameterNames.Contains).ToHashSet(StringComparer.Ordinal) ?? [];
            var assigned = syntax.Body?.Statements.Select(s => AssignedParameter(s, parameterNames)).ToList() ?? [];
            var problem =
                symbol.IsStatic ? "is static"
                : symbol.DeclaredAccessibility != Accessibility.Public ? "isn't public"
                : syntax.Body is null ? "has no block body"
                : syntax.Initializer?.ArgumentList.Arguments.Any(a => a.NameColon is not null || !a.RefKindKeyword.IsKind(SyntaxKind.None)) == true
                    ? $"passes named or ref arguments to {syntax.Initializer.ThisOrBaseKeyword.ValueText}(...)"
                : assigned.Any(a => a is null) ? "does more than assign its parameters to properties of the same name"
                : assigned.Any(a => passed.Contains(a!)) ? "assigns a parameter it also passes to its initializer"
                : parameterNames.Any(p => !passed.Contains(p) && !assigned.Contains(p)) ? "has a parameter it neither assigns nor passes to its initializer"
                : null;
            if (problem is not null)
            {
                Report(CodeDiagnosticIds.UnsupportedMember, $"A constructor of '{owner}' {problem}, so it was skipped.", syntax.Identifier.GetLocation(), ownerPath);
                return null;
            }

            var constructor = new CodeConstructor { Description = Description(syntax), Initializer = initializer };
            constructor.Attributes.AddRange(Attributes(syntax.AttributeLists, $"{path}.Attributes", 0, "method"));
            constructor.Parameters.AddRange(ReadParameters(syntax.ParameterList, symbol.Parameters, path));
            return constructor;
        }

        /// <summary>
        /// The parameter assigned by <c>this.Name = name;</c> or <c>Name = name;</c>, the only
        /// statements the generator writes in a constructor; otherwise <see langword="null"/>.
        /// </summary>
        private static string? AssignedParameter(StatementSyntax statement, HashSet<string> parameters)
        {
            if (statement is not ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment }
                || assignment.Right is not IdentifierNameSyntax { Identifier.ValueText: var parameter }
                || !parameters.Contains(parameter))
                return null;
            var target = assignment.Left switch
            {
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax name } => name.Identifier.ValueText,
                IdentifierNameSyntax name => name.Identifier.ValueText,
                _ => null
            };
            return target is not null && string.Equals(target, parameter, StringComparison.OrdinalIgnoreCase) ? parameter : null;
        }

        private CodeMethod? ReadMethod(MethodDeclarationSyntax syntax, string path, string ownerPath)
        {
            var symbol = Model(syntax).GetDeclaredSymbol(syntax)!;
            var name = $"{syntax.Identifier.ValueText}";
            var isPartial = syntax.Modifiers.Any(SyntaxKind.PartialKeyword);
            if (isPartial && (syntax.Body is not null || syntax.ExpressionBody is not null))
                return null; // A developer's implementation of a partial method: theirs, not the spec's.

            var problem =
                !isPartial ? "has a body; specs hold partial method signatures only"
                : symbol.IsStatic ? "is static"
                : syntax.TypeParameterList is not null ? "is generic"
                : null;
            if (problem is not null)
            {
                Report(CodeDiagnosticIds.UnsupportedMember, $"Method '{name}' {problem}, so it was skipped.", syntax.Identifier.GetLocation(), ownerPath);
                return null;
            }

            // A partial method with an accessibility modifier must be implemented (C# 9).
            var requiresImplementation = syntax.Modifiers.Any(m => m.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.InternalKeyword);
            var method = new CodeMethod
            {
                Name = Pascal(name, syntax.Identifier, "method", path),
                RequiresImplementation = requiresImplementation,
                Description = Description(syntax)
            };
            var returnType = TypeRef(syntax.ReturnType, symbol.ReturnType, $"{path}.ReturnType");
            if (CodeSpecNormalizer.IsTask(returnType))
            {
                method.Asynchronous = true;
                method.ReturnType = returnType.TypeArguments.FirstOrDefault();
            }
            else if (!(returnType.IsKeyword && returnType.Name == "void"))
            {
                method.ReturnType = returnType;
            }
            method.Attributes.AddRange(Attributes(syntax.AttributeLists, $"{path}.Attributes", 0, "method"));
            method.Parameters.AddRange(ReadParameters(syntax.ParameterList, symbol.Parameters, path));
            return method;
        }

        private IEnumerable<CodeParameter> ReadParameters(ParameterListSyntax list, IReadOnlyList<IParameterSymbol> symbols, string ownerPath)
        {
            for (var i = 0; i < list.Parameters.Count; i++)
            {
                var syntax = list.Parameters[i];
                var symbol = symbols[i];
                var path = $"{ownerPath}.Parameters[{i}]";
                var name = syntax.Identifier.ValueText;
                if (IdentifierRules.TryToCamelCase(name, out var expected))
                    CheckName(name, expected.TrimStart('@'), syntax.Identifier, "parameter", path);

                var parameter = new CodeParameter
                {
                    Name = name,
                    Order = i,
                    Type = TypeRef(syntax.Type!, symbol.Type, $"{path}.Type"),
                    Modifier = symbol.IsParams ? CodeParameterModifier.Params : symbol.RefKind switch
                    {
                        RefKind.Ref => CodeParameterModifier.Ref,
                        RefKind.Out => CodeParameterModifier.Out,
                        RefKind.In or RefKind.RefReadOnlyParameter => CodeParameterModifier.In,
                        _ => CodeParameterModifier.None
                    },
                    DefaultValue = syntax.Default?.Value.ToString()
                };
                parameter.Attributes.AddRange(Attributes(syntax.AttributeLists, $"{path}.Attributes", 0, "param"));
                yield return parameter;
            }
        }
        #endregion

        #region Type references
        /// <summary>
        /// The spec type for a written type: from the semantic model when it resolves, else as
        /// written (with a warning, and the file's usings added so the generated code still finds it).
        /// </summary>
        private CodeTypeRef TypeRef(TypeSyntax syntax, ITypeSymbol? symbol, string? specPath)
        {
            symbol ??= Model(syntax).GetTypeInfo(syntax).Type;
            if (!ContainsError(symbol))
                return FromSymbol(symbol!);

            _needUsings.Add(syntax.SyntaxTree);
            var written = syntax.ToString();
            if (_reportedUnresolved.Add(written))
                Report(CodeDiagnosticIds.UnresolvedSourceType,
                    $"'{written}' couldn't be resolved, so it was kept as written and the file's usings were added to the spec. Reference its assembly (CodeParseOptions.References) to resolve it.",
                    syntax, specPath);
            try
            {
                return CodeTypeRef.FromSyntax(syntax);
            }
            catch (CodeSpecException)
            {
                return new CodeTypeRef(written);
            }
        }

        private IEnumerable<string> FileUsings(SyntaxTree tree)
            => tree.GetRoot().DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                .OfType<UsingDirectiveSyntax>()
                .Where(u => u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None) && u.GlobalKeyword.IsKind(SyntaxKind.None) && u.Name is not null)
                .Select(u => u.Name!.ToString().Replace("global::", string.Empty, StringComparison.Ordinal));
        #endregion

        #region Attributes
        private void ReadAssemblyAttributes(SyntaxTree tree)
        {
            var unit = (CompilationUnitSyntax)tree.GetRoot();
            foreach (var list in unit.AttributeLists)
            {
                if (list.Target?.Identifier.ValueText != "assembly")
                {
                    Report(CodeDiagnosticIds.UnsupportedMember, $"'[{list.Target?.Identifier.ValueText}: ...]' attributes can't be expressed in a spec and were skipped.", list, null);
                    continue;
                }
                foreach (var syntax in list.Attributes)
                {
                    var attribute = ReadAttribute(syntax, $"Attributes[{_assembly.Attributes.Count}]");
                    if (attribute.Type.Name is "AssemblyVersionAttribute" or "AssemblyFileVersionAttribute" or "AssemblyInformationalVersionAttribute")
                        Report(CodeDiagnosticIds.UnsupportedMember, $"[{syntax}] was skipped: the generated project sets the version from the spec.", syntax, null);
                    else
                        _assembly.Attributes.Add(attribute);
                }
            }
        }

        /// <summary>A type's attributes, without the generator's own <c>[GeneratedCode]</c>.</summary>
        private IEnumerable<CodeAttribute> TypeAttributes(SyntaxList<AttributeListSyntax> lists, string path, int offset)
            => Attributes(lists, path, offset, "type").Where(a => !IsOwnGeneratedCode(a));

        /// <summary>The attributes of the lists with no target or <paramref name="target"/>. Others are skipped with a warning.</summary>
        private List<CodeAttribute> Attributes(SyntaxList<AttributeListSyntax> lists, string path, int offset, string? target)
        {
            List<CodeAttribute> attributes = [];
            foreach (var list in lists)
            {
                if (list.Target is { } specifier && specifier.Identifier.ValueText != target)
                {
                    Report(CodeDiagnosticIds.UnsupportedMember, $"'[{specifier.Identifier.ValueText}: ...]' attributes can't be expressed in a spec and were skipped.", list, path);
                    continue;
                }
                foreach (var syntax in list.Attributes)
                    attributes.Add(ReadAttribute(syntax, $"{path}[{offset + attributes.Count}]"));
            }
            return attributes;
        }

        private static bool IsAttribute(CodeTypeRef type, string? @namespace, string name)
        {
            static string Short(string n) => n.EndsWith("Attribute", StringComparison.Ordinal) && n.Length > "Attribute".Length ? n[..^"Attribute".Length] : n;
            return type.Name is not null
                && Short(type.Name) == Short(name)
                && (type.Namespace is null || @namespace is null || type.Namespace == @namespace);
        }

        private static bool IsOwnGeneratedCode(CodeAttribute attribute)
            => IsAttribute(attribute.Type, "System.CodeDom.Compiler", "GeneratedCode")
                && attribute.Arguments.FirstOrDefault() is { Value: "Gears.Framework" };

        private CodeAttribute ReadAttribute(AttributeSyntax syntax, string path)
        {
            var model = Model(syntax);
            var info = model.GetSymbolInfo(syntax);
            var constructor = info.Symbol as IMethodSymbol ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
            var type = constructor?.ContainingType is { TypeKind: not TypeKind.Error } attributeType
                ? FromSymbol(attributeType)
                : TypeRef(syntax.Name, null, $"{path}.Type");
            type.Nullable = false;

            var attribute = new CodeAttribute { Type = type };
            var arguments = syntax.ArgumentList?.Arguments ?? default;
            for (var i = 0; i < arguments.Count; i++)
            {
                var argument = ReadValue(arguments[i].Expression, model);
                argument.Order = i;
                if (arguments[i].NameEquals is { } nameEquals)
                {
                    argument.ArgumentFormat = CodeArgumentFormat.NameEquals;
                    argument.Name = nameEquals.Name.Identifier.ValueText;
                }
                else if (arguments[i].NameColon is { } nameColon)
                {
                    argument.ArgumentFormat = CodeArgumentFormat.NameColon;
                    argument.Name = nameColon.Name.Identifier.ValueText;
                }
                attribute.Arguments.Add(argument);
            }
            return attribute;
        }

        /// <summary>
        /// An attribute argument by its shape: literals, <c>typeof</c>, <c>nameof</c>, enum members
        /// and arrays get their kind; anything else is kept verbatim as an expression.
        /// </summary>
        private CodeArgument ReadValue(ExpressionSyntax expression, SemanticModel model)
        {
            switch (expression)
            {
                case LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression }:
                    return new CodeArgument { Kind = CodeArgumentKind.Null };
                case LiteralExpressionSyntax literal when literal.Token.Value is { } value:
                    return Literal(value, negate: false);
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression, Operand: LiteralExpressionSyntax { Token.Value: { } value } }
                    when value is not (string or char or bool):
                    return Literal(value, negate: true);
                case TypeOfExpressionSyntax typeOf when !typeOf.Type.DescendantNodesAndSelf().OfType<OmittedTypeArgumentSyntax>().Any():
                    return new CodeArgument { Kind = CodeArgumentKind.TypeOf, Value = TypeRef(typeOf.Type, null, null).ToString(qualified: true) };
                case InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }, ArgumentList.Arguments: [var nameOf] }:
                    return new CodeArgument { Kind = CodeArgumentKind.NameOf, Value = nameOf.Expression.ToString() };
                case ArrayCreationExpressionSyntax { Type.RankSpecifiers: [{ Rank: 1 }], Initializer: { } initializer } array:
                    return Array(TypeRef(array.Type.ElementType, null, null), initializer.Expressions, model);
                case ImplicitArrayCreationExpressionSyntax implicitArray
                    when model.GetTypeInfo(implicitArray).ConvertedType is IArrayTypeSymbol { Rank: 1 } arrayType && !ContainsError(arrayType.ElementType):
                    return Array(FromSymbol(arrayType.ElementType), implicitArray.Initializer.Expressions, model);
                case CollectionExpressionSyntax collection
                    when collection.Elements.All(e => e is ExpressionElementSyntax)
                         && model.GetTypeInfo(collection).ConvertedType is IArrayTypeSymbol { Rank: 1 } collectionType && !ContainsError(collectionType.ElementType):
                    return Array(FromSymbol(collectionType.ElementType), collection.Elements.Cast<ExpressionElementSyntax>().Select(e => e.Expression), model);
            }

            if (model.GetTypeInfo(expression).Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType && EnumMembers(expression, model, enumType) is { } members)
                return new CodeArgument { Kind = CodeArgumentKind.Enum, Type = FromSymbol(enumType), Value = string.Join(" | ", members) };

            return new CodeArgument { Kind = CodeArgumentKind.Expression, Value = expression.ToString() };
        }

        private static CodeArgument Literal(object value, bool negate)
        {
            var text = value switch
            {
                string s => s,
                char c => c.ToString(),
                bool b => b ? "true" : "false",
                _ => (negate ? "-" : string.Empty) + Convert.ToString(value, CultureInfo.InvariantCulture)
            };
            return new CodeArgument { Kind = CodeArgumentKind.Literal, Type = CodeTypeRef.From(value.GetType()), Value = text };
        }

        private CodeArgument Array(CodeTypeRef element, IEnumerable<ExpressionSyntax> items, SemanticModel model)
        {
            var argument = new CodeArgument { Kind = CodeArgumentKind.Array, Type = element, Items = [] };
            foreach (var item in items)
            {
                var value = ReadValue(item, model);
                // Items default to the element type, so leave it off when it's the same.
                if (value.Type is not null && value.Type == element)
                    value.Type = null;
                argument.Items.Add(value);
            }
            return argument;
        }

        /// <summary>The member names of <c>E.A</c> or <c>E.A | E.B</c>, or <see langword="null"/> for any other shape.</summary>
        private static List<string>? EnumMembers(ExpressionSyntax expression, SemanticModel model, INamedTypeSymbol enumType)
        {
            switch (expression)
            {
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.BitwiseOrExpression } or:
                    return EnumMembers(or.Left, model, enumType) is { } left && EnumMembers(or.Right, model, enumType) is { } right
                        ? [.. left, .. right]
                        : null;
                case ParenthesizedExpressionSyntax parenthesized:
                    return EnumMembers(parenthesized.Expression, model, enumType);
                case MemberAccessExpressionSyntax access
                    when model.GetSymbolInfo(access).Symbol is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.ContainingType, enumType):
                    return [field.Name];
                default:
                    return null;
            }
        }
        #endregion
    }
}
