using System.Diagnostics;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Gears.Code;

/// <summary>
/// Turns a spec into a project's files, in memory:
/// <list type="bullet">
/// <item>one <c>.g.cs</c> per interface, enum and class, with an auto-generated header,
/// <c>#nullable enable</c>, a file-scoped namespace, only the usings it needs, and
/// <c>[GeneratedCode]</c>;</item>
/// <item><c>AssemblyInfo.g.cs</c> for <see cref="CodeAssembly.Attributes"/>, when there are any;</item>
/// <item>the <c>.csproj</c> (see <see cref="CsprojGenerator"/>);</item>
/// <item>a partial-class scaffold per partial class, for developers' code.</item>
/// </list>
/// Write the result with <see cref="CodeWriter.WriteTo"/>, or compile its
/// <see cref="GeneratedCode.SyntaxTrees"/>.
/// </summary>
public static class CSharpGenerator
{
    private static readonly string ToolVersion =
        typeof(CSharpGenerator).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>
    /// Validates the spec and generates its files. A spec with validation errors produces no
    /// files: the result carries the errors. Warnings are passed through.
    /// </summary>
    public static CodeResult<GeneratedCode> Generate(CodeAssembly assembly, CodeGenerationOptions? options = null)
        => GenerateLogged(assembly, options, null);

    internal static CodeResult<GeneratedCode> GenerateLogged(CodeAssembly assembly, CodeGenerationOptions? options, ILogger? fallbackLogger)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        options ??= new CodeGenerationOptions();
        var logger = (options.Logger ?? fallbackLogger).OrNull();
        var start = Stopwatch.GetTimestamp();

        var result = GenerateCore(assembly, options);
        logger.LogDiagnostics(result.Diagnostics);
        if (result.Value is { } code && logger.IsEnabled(LogLevel.Trace))
            foreach (var file in code.Files)
                logger.LogTrace("Generated {Path} ({Kind}, {Length} chars).", file.Path, file.Kind, file.Content.Length);
        logger.LogStage(CodeDiagnosticStage.Generate, assembly.Name, result, start, $"{result.Value?.Files.Count ?? 0} file(s)");
        return result;
    }

    private static CodeResult<GeneratedCode> GenerateCore(CodeAssembly assembly, CodeGenerationOptions options)
    {
        var validation = SpecValidator.Validate(assembly);
        if (!validation.Success)
            return new(null, validation.Diagnostics);

        List<CodeDiagnostic> diagnostics = [.. validation.Diagnostics];
        try
        {
            var files = new Run(assembly, options, diagnostics).Files();
            return new(new GeneratedCode(assembly, files), diagnostics);
        }
        catch (CodeSpecException e)
        {
            // The validator runs the same checks, so this means the two have drifted apart.
            diagnostics.Add(new CodeDiagnostic(CodeDiagnosticIds.GenerationFailed, CodeDiagnosticSeverity.Error,
                $"Generation failed after validation passed: {e.Message} ({e.Id})"));
            return new(null, diagnostics);
        }
    }

    /// <summary>The usings of a type's generated file. The parser compares them with a file's actual usings to recover <see cref="CodeAssembly.Usings"/>.</summary>
    internal static IReadOnlyList<string> UsingsFor(CodeAssembly assembly, CodeGenerationContext context, CodeTypeDefinition type)
    {
        var references = assembly.GetTypeReferences(type);
        if (type is CodeClass codeClass && context.SourceNameAttribute is not null
            && codeClass.Properties.Any(p => context.NeedsSourceNameAttribute(p, CodeIdentifier.ToPascalIdentifier(p.Name))))
            references = references.Concat(context.SourceNameAttribute.SelfAndDescendants());
        return context.UsingsFor(assembly, references, type.GetNamespace());
    }

    private sealed class Run(CodeAssembly assembly, CodeGenerationOptions options, List<CodeDiagnostic> diagnostics)
    {
        private readonly CodeGenerationContext _context = CodeGenerationContext.For(assembly);
        private readonly string _rootNamespace = assembly.GetRootNamespace();
        private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

        internal List<GeneratedFile> Files()
        {
            List<GeneratedFile> sources = [];
            List<GeneratedFile> scaffolds = [];

            for (var i = 0; i < assembly.Interfaces.Count; i++)
            {
                var type = assembly.Interfaces[i];
                var path = $"Interfaces[{i}]";
                sources.Add(TypeFile(type, path, type.GetInterfaceDeclaration(_context, path)));
            }
            for (var i = 0; i < assembly.Enums.Count; i++)
            {
                var type = assembly.Enums[i];
                var path = $"Enums[{i}]";
                sources.Add(TypeFile(type, path, type.GetEnumDeclaration(_context, path)));
            }
            for (var i = 0; i < assembly.Classes.Count; i++)
            {
                var type = assembly.Classes[i];
                var path = $"Classes[{i}]";
                var file = TypeFile(type, path, type.GetClassDeclaration(_context, path));
                sources.Add(file);
                if (options.IncludeScaffolds && type.Is(CodeClassModifiers.Partial))
                    scaffolds.Add(Scaffold(type, path, file.Path));
            }

            if (assembly.Attributes.Count > 0)
                sources.Add(AssemblyInfo());

            List<GeneratedFile> files = [.. sources];
            if (options.IncludeProject)
                files.Add(CsprojGenerator.Generate(assembly, options, diagnostics));
            files.AddRange(scaffolds);
            return files;
        }

        private GeneratedFile TypeFile(CodeTypeDefinition type, string specPath, MemberDeclarationSyntax declaration)
        {
            var ns = type.GetNamespace();
            if (options.GeneratedCodeAttribute)
            {
                // The doc comment sits on the declaration's first token; keep it above the new attribute.
                var leading = declaration.GetLeadingTrivia();
                declaration = declaration.WithoutLeadingTrivia().AddAttributeLists(GeneratedCodeAttribute()).WithLeadingTrivia(leading);
            }

            var unit = CompilationUnit()
                .AddUsings(Usings(UsingsFor(assembly, _context, type)))
                .AddMembers(FileScopedNamespaceDeclaration(ParseName(ns)).AddMembers(declaration));
            var path = UniquePath(FolderFor(ns), type.GetPascalName().TrimStart('@'), ns);
            return Source(unit, path, specPath);
        }

        private GeneratedFile AssemblyInfo()
        {
            var unit = CompilationUnit()
                .AddUsings(Usings(_context.UsingsFor(assembly, assembly.GetAssemblyAttributeTypeReferences(), ownNamespace: string.Empty)))
                .AddAttributeLists(assembly.Attributes.GetAttributeListSyntaxes(_context, "Attributes", SyntaxKind.AssemblyKeyword));
            return Source(unit, UniquePath(string.Empty, "AssemblyInfo", null), "Attributes");
        }

        private GeneratedFile Source(CompilationUnitSyntax unit, string path, string specPath)
        {
            var formatted = Format(unit);
            formatted = formatted.WithLeadingTrivia(Header().AddRange(formatted.GetLeadingTrivia()));
            var text = formatted.ToFullString();
            return new GeneratedFile(path, text, GeneratedFileKind.Source, ParseWithAnnotations(formatted, text, path), specPath);
        }

        /// <summary>
        /// Parses the file's text, so the tree that gets compiled means exactly what the file on
        /// disk means (a tree assembled from factory nodes can differ: token values keep their
        /// CLR types, and hand-built trivia can trip the compiler), then copies the spec-path
        /// annotations across by matching each annotated node's span and kind.
        /// </summary>
        private static SyntaxTree ParseWithAnnotations(SyntaxNode built, string text, string path)
        {
            var tree = CSharpSyntaxTree.ParseText(text, path: path, encoding: Encoding.UTF8);
            var root = tree.GetRoot();
            Dictionary<SyntaxNode, SyntaxAnnotation[]> annotations = [];
            foreach (var node in built.GetAnnotatedNodes(CodeSpecPath.AnnotationKind))
            {
                var match = root.FindNode(node.Span, getInnermostNodeForTie: true)
                    .AncestorsAndSelf()
                    .TakeWhile(n => n.Span == node.Span)
                    .FirstOrDefault(n => n.RawKind == node.RawKind);
                if (match is not null)
                    annotations[match] = [.. node.GetAnnotations(CodeSpecPath.AnnotationKind)];
            }
            root = root.ReplaceNodes(annotations.Keys, (original, rewritten) => rewritten.WithAdditionalAnnotations(annotations[original]));
            return tree.WithRootAndOptions(root, tree.Options);
        }

        /// <summary>
        /// The developer's half of a partial class: an empty body, plus a throwing stub for each
        /// method they must implement, so the project compiles until they do.
        /// </summary>
        private GeneratedFile Scaffold(CodeClass codeClass, string specPath, string generatedPath)
        {
            var ns = codeClass.GetNamespace();
            var stubs = codeClass.Methods
                .Where(m => m.RequiresImplementation)
                .Select(m => (MemberDeclarationSyntax)m.GetImplementationStub(_context))
                .ToArray();
            var declaration = ClassDeclaration(CodeIdentifier.Token(codeClass.GetPascalName()))
                .AddModifiers(CodeDocumentationExtensions.Public, Token(SyntaxKind.PartialKeyword))
                .AddMembers(stubs);

            // Only what the stubs' signatures need, not everything the generated half uses.
            var stubTypes = codeClass.Methods
                .Where(m => m.RequiresImplementation)
                .SelectMany(m => m.Parameters.Select(p => p.Type).Prepend(m.GetEffectiveReturnType()))
                .SelectMany(t => t.SelfAndDescendants());
            var unit = CompilationUnit()
                .AddUsings(Usings(_context.UsingsFor(assembly, stubTypes, ns)))
                .AddMembers(FileScopedNamespaceDeclaration(ParseName(ns)).AddMembers(declaration));
            var formatted = Format(unit);
            var eol = options.EndOfLine;
            var comment = ParseLeadingTrivia(
                $"// The developer half of {codeClass.GetPascalName()}. Gears.Framework created this file once and never changes it;{eol}" +
                $"// add custom code here. The generated half is {Path.GetFileName(generatedPath)}.{eol}{eol}");
            formatted = formatted.WithLeadingTrivia(comment.AddRange(formatted.GetLeadingTrivia()));

            var path = generatedPath.EndsWith(options.FileExtension, StringComparison.OrdinalIgnoreCase)
                ? generatedPath[..^options.FileExtension.Length] + ".cs"
                : generatedPath + ".cs";
            var text = formatted.ToFullString();
            return new GeneratedFile(path, text, GeneratedFileKind.Scaffold, CSharpSyntaxTree.ParseText(text, path: path, encoding: Encoding.UTF8), specPath);
        }

        /// <summary>Formats a file and adds the blank line <c>NormalizeWhitespace</c> leaves out after <c>namespace X;</c>.</summary>
        private CompilationUnitSyntax Format(CompilationUnitSyntax unit)
        {
            var eol = options.EndOfLine;
            var formatted = CodeFormatting.Format(unit, eol);
            var last = formatted.GetLastToken();
            formatted = formatted.ReplaceToken(last, last.WithTrailingTrivia(last.TrailingTrivia.Add(EndOfLine(eol))));
            var ns = formatted.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
            if (ns is null)
                return formatted;
            var semicolon = ns.SemicolonToken;
            return formatted.ReplaceToken(semicolon, semicolon.WithTrailingTrivia(EndOfLine(eol), EndOfLine(eol)));
        }

        private SyntaxTriviaList Header()
        {
            var eol = options.EndOfLine;
            var note = options.HeaderNote?.ReplaceLineEndings(" ").Trim();
            return ParseLeadingTrivia(
                $"// <auto-generated>{eol}" +
                $"//     {GeneratedFile.Marker} {ToolVersion} from spec '{assembly.Name}'.{eol}" +
                (string.IsNullOrEmpty(note) ? "" : $"//     {note}{eol}") +
                $"// </auto-generated>{eol}" +
                $"#nullable enable{eol}{eol}");
        }

        private static AttributeListSyntax GeneratedCodeAttribute()
            => AttributeList(SingletonSeparatedList(
                Attribute(ParseName("global::System.CodeDom.Compiler.GeneratedCode"))
                    .AddArgumentListArguments(
                        AttributeArgument(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal("Gears.Framework"))),
                        AttributeArgument(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(ToolVersion))))));

        private static UsingDirectiveSyntax[] Usings(IEnumerable<string> namespaces)
            => namespaces.Select(n => UsingDirective(ParseName(n))).ToArray();

        /// <summary>The folder for a namespace: relative to the root namespace when inside it, else the whole namespace.</summary>
        private string FolderFor(string ns)
        {
            if (!options.NamespaceFolders || ns == _rootNamespace)
                return string.Empty;
            var relative = ns.StartsWith(_rootNamespace + ".", StringComparison.Ordinal) ? ns[(_rootNamespace.Length + 1)..] : ns;
            return relative.Replace('.', '/');
        }

        /// <summary>
        /// <c>folder/name.g.cs</c>, or <c>folder/Namespace.name.g.cs</c> when that is taken (same
        /// type name in two namespaces without namespace folders).
        /// </summary>
        private string UniquePath(string folder, string name, string? ns)
        {
            string Combine(string fileName) => folder.Length == 0 ? fileName : $"{folder}/{fileName}";
            var path = Combine(name + options.FileExtension);
            if (ns is not null && _paths.Contains(path))
                path = Combine($"{ns}.{name}{options.FileExtension}");
            for (var n = 2; _paths.Contains(path); n++)
                path = Combine($"{name}{n}{options.FileExtension}");
            _paths.Add(path);
            return path;
        }
    }
}
