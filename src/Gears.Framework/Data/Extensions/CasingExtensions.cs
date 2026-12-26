using System.Globalization;
using System.Runtime.CompilerServices;
using Gears.Data.Types;

namespace Gears.Data.Conversion.Extensions;

/// <summary>
/// Converts identifiers between casing conventions. Word boundaries are detected at
/// lower-to-upper transitions, digits, and runs of separator characters (spaces, <c>_</c>, <c>-</c>, ...).
/// </summary>
public static class CasingExtensions
{
    private static readonly string[] s_sanitizeChars =
    [
        "!", "@", "#", "$", "%", "^", "&", "*", "(", ")", "_",
        "-", "+", "=", ",", "<", ">", "?", "/", "[", "{", "}", "]", "|",
        "\\", "~", "`", ":", ";", "\"", "'"
    ];

    /// <summary>
    /// Removes punctuation and symbol characters (<c>!@#$%^&amp;*()_-+=,&lt;&gt;?/[{}]|\~`:;"'</c>) from the string.
    /// </summary>
    public static string Sanitize(this string value)
    {
        foreach (var c in s_sanitizeChars)
            value = value.Replace(c, "");
        return value;
    }

    /// <summary>
    /// Converts the string to the given casing convention.
    /// </summary>
    /// <param name="value">The string to convert.</param>
    /// <param name="option">The casing convention; <see cref="CasingOption.None"/> returns the string unchanged.</param>
    public static string ToCase(this string value, CasingOption option)
        => option switch
        {
            CasingOption.SnakeCase => value.ToSnakeCase(),
            CasingOption.KebabCase => value.ToKebabCase(),
            CasingOption.UpperCase => value.ToUpper(),
            CasingOption.LowerCase => value.ToLower(),
            CasingOption.TrainCase => value.ToTrainCase(),
            CasingOption.CamelCase => value.ToCamelCase(),
            CasingOption.PascalCase => value.ToPascalCase(),
            CasingOption.TitleCase => value.ToTitleCase(),
            CasingOption.MacroCase => value.ToMacroCase(),
            CasingOption.UnderScoreCamelCase => value.ToUnderscoreCamelCase(),
            _ => value
        };

    /// <summary>Converts the string to <c>PascalCase</c>.</summary>
    public static string ToPascalCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForPascalOrCamelCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                newString[newIndex] = insertSeparator
                    ? char.ToUpperInvariant(value[i])
                    : char.ToLowerInvariant(value[i]);
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>camelCase</c>.</summary>
    public static string ToCamelCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = false;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForPascalOrCamelCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                newString[newIndex] = insertSeparator && !isFirstCharacter
                    ? char.ToUpperInvariant(value[i])
                    : char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>_camelCase</c> (camelCase with a leading underscore).</summary>
    public static string ToUnderscoreCamelCase(this string value)
    {
        int newIndex = 1;
        bool insertSeparator = false;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForPascalOrCamelCase(value) + 1];
        newString[0] = '_';
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                newString[newIndex] = insertSeparator && !isFirstCharacter
                    ? char.ToUpperInvariant(value[i])
                    : char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>kebab-case</c>.</summary>
    public static string ToKebabCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForKebabOrSnakeCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                if (insertSeparator && !isFirstCharacter)
                {
                    newString[newIndex] = '-';
                    newIndex++;
                }

                newString[newIndex] = char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>snake_case</c>.</summary>
    public static string ToSnakeCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForKebabOrSnakeCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                if (insertSeparator && !isFirstCharacter)
                {
                    newString[newIndex] = '_';
                    newIndex++;
                }

                newString[newIndex] = char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>MACRO_CASE</c>.</summary>
    public static string ToMacroCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForKebabOrSnakeCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                if (insertSeparator && !isFirstCharacter)
                {
                    newString[newIndex] = '_';
                    newIndex++;
                }

                newString[newIndex] = char.ToUpperInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>Train-Case</c>.</summary>
    public static string ToTrainCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForKebabOrSnakeCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                if (insertSeparator && !isFirstCharacter)
                {
                    newString[newIndex] = '-';
                    newIndex++;
                }

                newString[newIndex] = insertSeparator
                    ? char.ToUpperInvariant(value[i])
                    : char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>Converts the string to <c>Title Case</c> (words separated by spaces).</summary>
    public static string ToTitleCase(this string value)
    {
        int newIndex = 0;
        bool insertSeparator = true;
        bool isFirstCharacter = true;
        UnicodeCategory previous;
        UnicodeCategory current = UnicodeCategory.OtherSymbol;
        char[] newString = new char[value.Length + CalculateSpanSizeForKebabOrSnakeCase(value)];
        for (int i = 0; i < value.Length; i++)
        {
            previous = current;
            current = char.GetUnicodeCategory(value[i]);
            insertSeparator = (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) || insertSeparator;
            if (!IsSpecialCharacter(current))
            {
                if (insertSeparator && !isFirstCharacter)
                {
                    newString[newIndex] = ' ';
                    newIndex++;
                }

                newString[newIndex] = insertSeparator
                    ? char.ToUpperInvariant(value[i])
                    : char.ToLowerInvariant(value[i]);
                isFirstCharacter = false;
                insertSeparator = false;
                newIndex++;
            }
        }

        return new string(newString, 0, newIndex);
    }

    /// <summary>
    /// The number of characters a separated conversion adds (one per word boundary) minus the
    /// separator characters it drops.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CalculateSpanSizeForKebabOrSnakeCase(string text)
    {
        if (text.Length == 0)
            return 0;
        UnicodeCategory previous = char.GetUnicodeCategory(text[0]);
        UnicodeCategory current;
        int skips = IsSpecialCharacter(previous) ? 1 : 0;
        int divs = 0;
        for (int i = 1; i < text.Length; i++)
        {
            current = char.GetUnicodeCategory(text[i]);
            skips += IsSpecialCharacter(current) ? 1 : 0;
            divs += (previous != current && current is UnicodeCategory.UppercaseLetter or UnicodeCategory.DecimalDigitNumber) ||
                (IsSpecialCharacter(previous) && !IsSpecialCharacter(current)) ? 1 : 0;
            previous = current;
        }
        return divs - skips;
    }

    /// <summary>
    /// The (negative) number of separator characters a Pascal/camel conversion drops.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CalculateSpanSizeForPascalOrCamelCase(string text)
    {
        UnicodeCategory current;
        int skips = 0;
        for (int i = 0; i < text.Length - 1; i++)
        {
            current = char.GetUnicodeCategory(text[i]);
            skips -= IsSpecialCharacter(current) ? 1 : 0;
        }
        return skips;
    }

    /// <summary>
    /// Whether a character category acts as a word separator (anything but letters, digits and
    /// other punctuation).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsSpecialCharacter(UnicodeCategory category) =>
        category is not UnicodeCategory.UppercaseLetter
            and not UnicodeCategory.LowercaseLetter
            and not UnicodeCategory.DecimalDigitNumber
            and not UnicodeCategory.OtherPunctuation;
}
