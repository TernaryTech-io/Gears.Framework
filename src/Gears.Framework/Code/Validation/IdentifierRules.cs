using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace Gears.Code;

/// <summary>
/// Turns arbitrary names (CSV headers, column names, labels typed in the app builder) into C#
/// identifiers.
/// <list type="bullet">
/// <item>Words are split on anything that isn't a letter or digit (including <c>_</c>), on
/// lower-to-upper changes (<c>firstName</c>), before the last capital of an acronym
/// (<c>IPAddress</c> → <c>IP</c>, <c>Address</c>) and on digit-to-capital changes.</item>
/// <item>A name with no lowercase letters is treated as shouting: <c>FIRST_NAME</c> →
/// <c>FirstName</c>. Otherwise each word keeps its casing apart from the first letter, so
/// acronyms survive: <c>IPerson</c>, <c>IPAddress</c>.</item>
/// <item>A leading digit gets a <c>_</c> prefix (<c>2nd name</c> → <c>_2ndName</c>), and
/// reserved keywords are escaped (<c>class</c> → <c>@class</c>).</item>
/// </list>
/// Two different names can produce the same identifier (<c>first_name</c>, <c>FirstName</c>);
/// <see cref="SpecValidator"/> reports that as <see cref="CodeDiagnosticIds.DuplicateMemberName"/>.
/// </summary>
public static class IdentifierRules
{
    /// <summary>The PascalCase identifier for <paramref name="name"/>.</summary>
    /// <exception cref="CodeSpecException">The name has no letters or digits.</exception>
    public static string ToPascalCase(string name)
        => TryToPascalCase(name, out var identifier)
            ? identifier
            : throw Invalid(name);

    /// <summary>The camelCase identifier for <paramref name="name"/>.</summary>
    /// <exception cref="CodeSpecException">The name has no letters or digits.</exception>
    public static string ToCamelCase(string name)
        => TryToCamelCase(name, out var identifier)
            ? identifier
            : throw Invalid(name);

    /// <summary>Attempts to make a PascalCase identifier. See <see cref="IdentifierRules"/>.</summary>
    public static bool TryToPascalCase(string? name, [NotNullWhen(true)] out string? identifier)
    {
        identifier = null;
        var words = Words(name);
        if (words.Count == 0)
            return false;
        identifier = Finish(string.Concat(words.Select(Capitalize)));
        return true;
    }

    /// <summary>Attempts to make a camelCase identifier. See <see cref="IdentifierRules"/>.</summary>
    public static bool TryToCamelCase(string? name, [NotNullWhen(true)] out string? identifier)
    {
        identifier = null;
        var words = Words(name);
        if (words.Count == 0)
            return false;
        var first = words[0];
        // An acronym first word is lowered whole (IPAddress → ipAddress), anything else only its first letter.
        var head = first.All(c => !char.IsLower(c)) ? first.ToLowerInvariant() : char.ToLowerInvariant(first[0]) + first[1..];
        identifier = Finish(head + string.Concat(words.Skip(1).Select(Capitalize)));
        return true;
    }

    /// <summary>Whether <paramref name="name"/> is a valid C# identifier, optionally <c>@</c>-escaped.</summary>
    public static bool IsValidIdentifier([NotNullWhen(true)] string? name)
        => !string.IsNullOrEmpty(name) && SyntaxFacts.IsValidIdentifier(name.StartsWith('@') ? name[1..] : name);

    /// <summary>Whether <paramref name="name"/> is a valid dotted namespace, e.g. <c>Acme.Shop.Models</c>.</summary>
    public static bool IsValidNamespace([NotNullWhen(true)] string? name)
        => !string.IsNullOrWhiteSpace(name)
            && name.Split('.').All(part => SyntaxFacts.IsValidIdentifier(part) && SyntaxFacts.GetKeywordKind(part) == SyntaxKind.None);

    private static List<string> Words(string? name)
    {
        List<string> words = [];
        if (string.IsNullOrEmpty(name))
            return words;

        var shouting = !name.Any(char.IsLower);
        var current = new StringBuilder();
        void Flush()
        {
            if (current.Length > 0)
                words.Add(shouting ? current.ToString().ToLowerInvariant() : current.ToString());
            current.Clear();
        }

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c == '_' || !SyntaxFacts.IsIdentifierPartCharacter(c) || char.IsControl(c))
            {
                Flush();
                continue;
            }
            if (current.Length > 0 && !shouting)
            {
                var previous = current[^1];
                var boundary = (char.IsLower(previous) && char.IsUpper(c))
                    || (char.IsDigit(previous) && char.IsUpper(c))
                    || (char.IsUpper(previous) && char.IsUpper(c) && i + 1 < name.Length && char.IsLower(name[i + 1]));
                if (boundary)
                    Flush();
            }
            current.Append(c);
        }
        Flush();
        return words;
    }

    private static string Capitalize(string word)
        => char.ToUpperInvariant(word[0]) + word[1..];

    private static string Finish(string identifier)
    {
        if (!SyntaxFacts.IsIdentifierStartCharacter(identifier[0]))
            identifier = "_" + identifier;
        return SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;
    }

    private static CodeSpecException Invalid(string name)
        => new(CodeDiagnosticIds.InvalidIdentifier, $"'{name}' has no letters or digits, so it can't become a C# identifier.");
}
