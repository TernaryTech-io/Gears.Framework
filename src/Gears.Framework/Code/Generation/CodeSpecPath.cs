using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Gears.Code;

/// <summary>
/// Links generated syntax back to the spec. Every generated declaration, member, attribute,
/// argument and type carries an annotation with its spec path (<c>Classes[0].Properties[2]</c>,
/// the same format as <see cref="CodeDiagnostic.SpecPath"/>), so a compiler error can be shown on
/// the spec element that caused it.
/// </summary>
public static class CodeSpecPath
{
    /// <summary>The <see cref="SyntaxAnnotation.Kind"/> of spec-path annotations.</summary>
    public const string AnnotationKind = "Gears.Code.SpecPath";

    /// <summary>The spec path of <paramref name="node"/> or its nearest annotated ancestor.</summary>
    public static string? Find(SyntaxNode? node)
    {
        for (; node is not null; node = node.Parent)
        {
            var annotation = node.GetAnnotations(AnnotationKind).FirstOrDefault();
            if (annotation is not null)
                return annotation.Data;
        }
        return null;
    }

    /// <summary>The spec path at <paramref name="span"/> in a generated tree, e.g. a compiler diagnostic's location.</summary>
    public static string? Find(SyntaxTree tree, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var root = tree.GetRoot();
        if (!root.FullSpan.Contains(span))
            return null;
        return Find(root.FindNode(span, findInsideTrivia: false, getInnermostNodeForTie: true));
    }

    /// <summary>The spec path of a diagnostic's location, if it is in a generated tree.</summary>
    public static string? Find(Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        return diagnostic.Location.SourceTree is { } tree ? Find(tree, diagnostic.Location.SourceSpan) : null;
    }

    /// <summary>Annotates <paramref name="node"/> with <paramref name="path"/> (no-op when <see langword="null"/>).</summary>
    internal static T WithSpecPath<T>(this T node, string? path) where T : SyntaxNode
        => path is null ? node : node.WithAdditionalAnnotations(new SyntaxAnnotation(AnnotationKind, path));

    /// <summary><c>path.member</c>, or <see langword="null"/> when there's no path.</summary>
    internal static string? Child(string? path, string member)
        => path is null ? null : $"{path}.{member}";

    /// <summary><c>path[index]</c>, or <see langword="null"/> when there's no path.</summary>
    internal static string? Item(string? path, int index)
        => path is null ? null : $"{path}[{index}]";
}
