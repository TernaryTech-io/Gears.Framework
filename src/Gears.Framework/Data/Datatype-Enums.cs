using System.ComponentModel;
using Gears.Data.Types.Attributes;

namespace Gears.Data.Types;

/// <summary>
/// A culture, with its culture name (e.g. <c>"en-US"</c>) as the <see cref="DescriptionAttribute"/>.
/// </summary>
public enum Culture : long
{
    /// <summary>The current thread culture.</summary>
    [Description("current")]
    Current = -1,
    /// <summary>English (United States).</summary>
    [Description("en-US")]
    EnglishUS = 0,
    /// <summary>English (United Kingdom).</summary>
    [Description("en-GB")]
    EnglishGB = 1,
    /// <summary>Spanish (Spain).</summary>
    [Description("es-ES")]
    Spanish = 2,
    /// <summary>French (France).</summary>
    [Description("fr-FR")]
    French = 3,
    /// <summary>German (Germany).</summary>
    [Description("de-DE")]
    German = 4,
    /// <summary>Italian (Italy).</summary>
    [Description("it-IT")]
    Italian = 5,
    /// <summary>Portuguese (Portugal).</summary>
    [Description("pt-PT")]
    Portuguese = 6,
    /// <summary>Portuguese (Brazil).</summary>
    [Description("pt-BR")]
    PortugueseBR = 7,
    /// <summary>Chinese (Simplified, China).</summary>
    [Description("zh-CN")]
    Chinese = 8,
    /// <summary>Chinese (Traditional, Taiwan).</summary>
    [Description("zh-TW")]
    ChineseTW = 9,
    /// <summary>Japanese (Japan).</summary>
    [Description("ja-JP")]
    Japanese = 10,
    /// <summary>Korean (Korea).</summary>
    [Description("ko-KR")]
    Korean = 11,
    /// <summary>Russian (Russia).</summary>
    [Description("ru-RU")]
    Russian = 12,
    /// <summary>Arabic (Saudi Arabia).</summary>
    [Description("ar-SA")]
    Arabic = 13,
    /// <summary>Hindi (India).</summary>
    [Description("hi-IN")]
    Hindi = 14,
    /// <summary>Dutch (Netherlands).</summary>
    [Description("nl-NL")]
    Dutch = 15,
    /// <summary>Swedish (Sweden).</summary>
    [Description("sv-SE")]
    Swedish = 16,
    /// <summary>Norwegian Bokmål (Norway).</summary>
    [Description("nb-NO")]
    Norwegian = 17,
    /// <summary>Danish (Denmark).</summary>
    [Description("da-DK")]
    Danish = 18,
    /// <summary>Finnish (Finland).</summary>
    [Description("fi-FI")]
    Finnish = 19,
    /// <summary>Polish (Poland).</summary>
    [Description("pl-PL")]
    Polish = 20,
    /// <summary>Turkish (Türkiye).</summary>
    [Description("tr-TR")]
    Turkish = 21,
    /// <summary>Greek (Greece).</summary>
    [Description("el-GR")]
    Greek = 22,
    /// <summary>Hebrew (Israel).</summary>
    [Description("he-IL")]
    Hebrew = 23,
    /// <summary>Thai (Thailand).</summary>
    [Description("th-TH")]
    Thai = 24,
    /// <summary>Vietnamese (Vietnam).</summary>
    [Description("vi-VN")]
    Vietnamese = 25,
    /// <summary>A custom culture supplied separately.</summary>
    [Description("custom")]
    Custom = 26
}

/// <summary>
/// The cardinality of a relationship between two types.
/// </summary>
public enum RelationType : long
{
    /// <summary>No relationship.</summary>
    None = -1,
    /// <summary>One-to-one.</summary>
    OneToOne = 0,
    /// <summary>One-to-many.</summary>
    OneToMany = 1,
    /// <summary>Many-to-many.</summary>
    ManyToMany = 2,
    /// <summary>Many-to-one.</summary>
    ManyToOne = 3
}

/// <summary>
/// A display format for a value, with its composite format string as the <see cref="StringFormatAttribute"/>.
/// </summary>
public enum DataTypeFormat : long
{
    /// <summary>Number with group separators (<c>{0:N}</c>).</summary>
    [StringFormat("{0:N}")]
    Number = 0,
    /// <summary>Currency (<c>{0:C}</c>).</summary>
    [StringFormat("{0:C}")]
    Currency = 1,
    /// <summary>Integer digits (<c>{0:D}</c>).</summary>
    [StringFormat("{0:D}")]
    Decimal = 2,
    /// <summary>Percentage (<c>{0:P}</c>).</summary>
    [StringFormat("{0:P}")]
    Percent = 3,
    /// <summary>Floating point (<c>{0:#.#}</c>).</summary>
    [StringFormat("{0:#.#}")]
    FloatingPoint = 4,
    /// <summary>Plain string.</summary>
    [StringFormat("{0}")]
    String = 5,
    /// <summary>Boolean.</summary>
    [StringFormat("{0}")]
    Bool = 6,
    /// <summary>Short date (<c>{0:d}</c>).</summary>
    [StringFormat("{0:d}")]
    Date = 7,
    /// <summary>A related record.</summary>
    [StringFormat("{0}")]
    Relation = 8,
    /// <summary>An array of values.</summary>
    [StringFormat("{0}")]
    Array = 9,
    /// <summary>Binary data (<c>{0:B}</c>); limited to 16MB.</summary>
    [StringFormat("{0:B}")]
    Binary = 10
}

/// <summary>
/// A casing convention for formatting identifiers.
/// </summary>
public enum Casing : long
{
    /// <summary>Don't format.</summary>
    None = 0,
    /// <summary>PascalCase.</summary>
    PascalCase = 1,
    /// <summary>camelCase.</summary>
    CamelCase = 2,
    /// <summary>snake_case.</summary>
    SnakeCase = 3,
    /// <summary>kebab-case.</summary>
    KebabCase = 4,
    /// <summary>Train-Case.</summary>
    TrainCase = 5,
    /// <summary>ALL CAPS.</summary>
    AllCaps = 6,
    /// <summary>all lower.</summary>
    AllLower = 7,
}

/// <summary>
/// A casing convention accepted by <see cref="Conversion.Extensions.CasingExtensions.ToCase"/>.
/// </summary>
public enum CasingOption
{
    /// <summary>PascalCase.</summary>
    PascalCase,
    /// <summary>camelCase.</summary>
    CamelCase,
    /// <summary>_camelCase.</summary>
    UnderScoreCamelCase,
    /// <summary>kebab-case.</summary>
    KebabCase,
    /// <summary>snake_case.</summary>
    SnakeCase,
    /// <summary>MACRO_CASE.</summary>
    MacroCase,
    /// <summary>Train-Case.</summary>
    TrainCase,
    /// <summary>Title Case.</summary>
    TitleCase,
    /// <summary>lowercase.</summary>
    LowerCase,
    /// <summary>UPPERCASE.</summary>
    UpperCase,
    /// <summary>Leave unchanged.</summary>
    None
}
