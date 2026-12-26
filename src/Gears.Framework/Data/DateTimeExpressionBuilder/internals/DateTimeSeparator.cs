using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gears.Data.Conversion.ExpressionBuilders;

internal static class DateTimeSeparator
{
    internal static DateTimeSeparatorItem? Find(DateTimeSeparators separator) => separator switch
    {
        DateTimeSeparators.Hyphen => Hyphen,
        DateTimeSeparators.Slash => Slash,
        DateTimeSeparators.Period => Period,
        DateTimeSeparators.Space => Space,
        DateTimeSeparators.Colon => Colon,
        DateTimeSeparators.None => None,
        _ => null
    };
    internal static DateTimeSeparatorItem? Find(char separator) => Find(separator.ToString());
    internal static DateTimeSeparatorItem? Find(string separator) => separator switch
    {
        "-" => Hyphen,
        "/" => Slash,
        "." => Period,
        " " => Space,
        ":" => Colon,
        "" => None,
        _ => null
    };
    internal static DateTimeSeparatorItem FuzzyFind(string separator)
    {
        if (separator.Contains(Fuzzy.RegExString))
            return Fuzzy;
        if (separator.Contains(Hyphen.RegExString) || separator.Contains(Hyphen.Char))
            return Hyphen;
        if (separator.Contains(Slash.RegExString) || separator.Contains(Slash.Char))
            return Slash;
        if (separator.Contains(Period.RegExString) || separator.Contains(Period.Char))
            return Period;
        if (separator.Contains(Space.RegExString) || separator.Contains(Space.Char))
            return Space;
        if (separator.Contains(Colon.RegExString) || separator.Contains(Colon.Char))
            return Colon;
        return None;

    }
    internal static DateTimeSeparatorItem Hyphen = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Hyphen,
        RegExString = @"\-",
        Char = '-'
    };
    internal static DateTimeSeparatorItem Slash = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Slash,
        RegExString = @"\/",
        Char = '/'
    };
    internal static DateTimeSeparatorItem Period = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Period,
        RegExString = @"\.",
        Char = '.'
    };
    internal static DateTimeSeparatorItem Space = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Space,
        RegExString = @"\ ",
        Char = ' '
    };
    internal static DateTimeSeparatorItem Colon = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Colon,
        RegExString = @"\:",
        Char = ':'
    };
    internal static DateTimeSeparatorItem None = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.None,
        RegExString = @"",
        Char = '\0'
    };
    internal static DateTimeSeparatorItem Fuzzy = new DateTimeSeparatorItem
    {
        SeparatorType = DateTimeSeparators.Fuzzy,
        RegExString = @"-|\/|:|\.|\s",
        Char = '\0'
    };
    internal static DateTimeSeparatorItem Default(CultureInfo? culture = null, bool forDate = true)
    {
        string separator = string.Empty;
        if (culture != null)
            separator = forDate ? culture.DateTimeFormat.DateSeparator
                : culture.DateTimeFormat.TimeSeparator;
        else
            separator = forDate ? CultureInfo.CurrentCulture.DateTimeFormat.DateSeparator
                : CultureInfo.CurrentCulture.DateTimeFormat.TimeSeparator;
        return new DateTimeSeparatorItem { Char = separator.ToCharArray()[0], RegExString = $@"\{separator}", SeparatorType = DateTimeSeparators.Default };
    }
}

internal class DateTimeSeparatorItem
{
    internal required string RegExString;
    internal required char Char;
    internal required DateTimeSeparators SeparatorType;
}