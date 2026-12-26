using System.Runtime.Serialization;

namespace Gears.Data.Conversion.ExpressionBuilders;

public partial class DateTimeExpressionBuilder
{
    internal const string Date = @"(?<date>{x})";
    internal const string Month = @"(?<month>{x})";
    internal const string Year = @"(?<year>{x})";
    internal const string Day = @"(?<day>{x})";
    internal const string Time = @"(?<time>{x})";
    internal const string Hour = @"(?<hour>{x})";
    internal const string Minute = @"(?<minute>{x})";
    internal const string Second = @"(?<second>{x})";
    internal const string Fractional = @"(?<fractional>{x})";
    internal const string Designator = @"(?<designator>{x})";
    internal const string Separator = @"(?<sep{i}>{x})";
    internal const string CustomPart = @"(?<{i}>{x})";
    internal Dictionary<string, string[]> CustomParts { get; set; } = [];
    internal List<DateTimePart> YearParts { get; set; } = [];
    internal List<DateTimePart> MonthParts { get; set; } = [];
    internal List<DateTimePart> DayParts { get; set; } = [];
    internal List<DateTimePart> HourParts { get; set; } = [];
    internal List<DateTimePart> MinuteParts { get; set; } = [];
    internal List<DateTimePart> SecondParts { get; set; } = [];
    internal List<DateTimePart> FractionalParts { get; set; } = [];
    internal List<DateTimePart> DesignatorParts { get; set; } = [];
    internal List<DateTimeSeparatorItem> SeparatorParts = [];
    internal int SeparatorCount = 0;
    internal List<string> Groups { get; set; } = [];
    internal string? StartGroup { get; set; }
    internal string? EndGroup { get; set; }
    internal static Dictionary<DateTimePart, string> DateTimePartMap = new()
    {
        { DateTimePart.yy, @"(?<yy>(?<decade>[0-9]{1})(?<yearno>[0-9]{1}))" },
        { DateTimePart.yyyy, @"(?<yyyy>(?<millenium>[1-2]{1})(?<century>[0-9]{1})(?<twodigityear>(?<decade>[0-9]{1})(?<yearno>[0-9]{1})))" },
        { DateTimePart.MFuzzy, @"(?<MFuzzy>jan[a-z]*|feb[a-z]*|mar[a-z]*|apr[a-z]*|may[a-z]*|jun[a-z]*|jul[a-z]*|aug[a-z]*|sep[a-z]*|oct[a-z]*|nov[a-z]*|dec[a-z]*)" },
        { DateTimePart.MMMM, @"(?<MMMM>january|february|march|april|may|june|july|august|september|october|november|december)" },
        { DateTimePart.MMM, @"(?<MMM>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)" },
        { DateTimePart.MM, @"(?<MM>(?<M2>[0-1]{1})(?<M1>[0-9]{1}))" },
        { DateTimePart.M,  @"(?<M>(?<M2>[0-1]{1})?(?<M1>[0-9]{1}))" },
        { DateTimePart.dddd, @"(?<dddd>sunday|monday|tuesday|wednesday|thursday|friday|saturday)" },
        { DateTimePart.ddd, @"(?<dddd>Su|M|Tu|W|Th|F|Sa)" },
        { DateTimePart.dd,  @"(?<dd>([0-3]{1})([0-9]{1}))" },
        { DateTimePart.d,  @"(?<d>([0-3]{1})?([0-9]{1}))"},
        { DateTimePart.dFuzzy, @"(?<dddd>sun[a-z]*|mon[a-z]*|tue[a-z]*|wed[a-z]*|thur[a-z]*|fri[a-z]*|sat[a-z]*)" },
        { DateTimePart.T, @"(?<time>T)" },
        { DateTimePart.K, @"(?<kind>Kind)" },
        { DateTimePart.h,  @"(?<h>([0-2]{1})?([0-9]{1}))"},
        { DateTimePart.hh,  @"(?<hh>([0-2]{1})([0-9]{1}))"},
        { DateTimePart.m,  @"(?<m>([0-5]{1})?([0-9]{1}))"},
        { DateTimePart.mm,  @"(?<mm>([0-5]{1})([0-9]{1}))"},
        { DateTimePart.s,  @"(?<s>([0-5]{1})?([0-9]{1}))"},
        { DateTimePart.ss,  @"(?<ss>([0-5]{1})([0-9]{1}))"},
        { DateTimePart.f,  @"(?<f>[0-9]{7}\w+)"},
        { DateTimePart.F,  @"(?<f>[0-9]{7}\w+)"},
        { DateTimePart.t,  @"(?<t>am?|pm?)"},
        { DateTimePart.tt,  @"(?<t>am|pm)"},
    };
    internal static Dictionary<DateTimeBookEnds, string> FuzzyDateBookEndMap = new()
    {
        { DateTimeBookEnds.Start, @"(?<start>^|.)" },
        { DateTimeBookEnds.StartNoDigit, @"(?<start>^|\D)" },
        { DateTimeBookEnds.End, @"(?<end>$|.)" },
        { DateTimeBookEnds.EndNoDigit, @"(?<end>$|\D)" }
    };
    internal string? BuildYearExpression()
    {
        if (YearParts.Count == 0)
            return null;
        string[] parts = YearParts.Select(e => DateTimePartMap[e]).ToArray();
        return Year.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildMonthExpression()
    {
        if (MonthParts.Count == 0)
            return null;
        string[] parts = MonthParts.Select(e => DateTimePartMap[e]).ToArray();
        return Month.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildDayExpression()
    {
        if (DayParts.Count == 0)
            return null;
        string[] parts = DayParts.Select(e => DateTimePartMap[e]).ToArray();
        return Day.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildHourExpression()
    {
        if (HourParts.Count == 0)
            return null;
        string[] parts = HourParts.Select(e => DateTimePartMap[e]).ToArray();
        return Hour.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildMinuteExpression()
    {
        if (HourParts.Count == 0)
            return null;
        string[] parts = MinuteParts.Select(e => DateTimePartMap[e]).ToArray();
        return Minute.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildSecondExpression()
    {
        if (HourParts.Count == 0)
            return null;
        string[] parts = SecondParts.Select(e => DateTimePartMap[e]).ToArray();
        return Second.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildFractionalExpression()
    {
        if (HourParts.Count == 0)
            return null;
        string[] parts = FractionalParts.Select(e => DateTimePartMap[e]).ToArray();
        return Fractional.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildDesignatorExpression()
    {
        if (HourParts.Count == 0)
            return null;
        string[] parts = DesignatorParts.Select(e => DateTimePartMap[e]).ToArray();
        return Designator.Replace("{x}", string.Join("|", parts));
    }
    internal string? BuildCustomPartsExpression(string uniqueName, string[] customExpressions)
    {
        CustomParts.Add(uniqueName, customExpressions);
        return CustomPart.Replace("{i}", uniqueName).Replace("{x}", string.Join("|", customExpressions));
    }
    internal string? BuildSeparatorExpression(int sepCount)
    {
        if (SeparatorParts.Count == 0)
            return null;
        var seperator = Separator.Replace("{i}", sepCount.ToString());
        string[] parts = SeparatorParts.Select(e => e.RegExString).ToArray();
        return seperator.Replace("{x}", string.Join("|", parts));
    }
    internal DateTimeExpressionBuilder WithMonthParts(params DateTimePart[] parts)
    {
        MonthParts = parts.ToList();
        Groups.Add(BuildMonthExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithDayParts(params DateTimePart[] parts)
    {
        DayParts = parts.ToList();
        Groups.Add(BuildDayExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithYearParts(params DateTimePart[] parts)
    {
        YearParts = parts.ToList();
        Groups.Add(BuildYearExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithHourParts(params DateTimePart[] parts)
    {
        HourParts = parts.ToList();
        Groups.Add(BuildHourExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithMinuteParts(params DateTimePart[] parts)
    {
        MinuteParts = parts.ToList();
        Groups.Add(BuildMinuteExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithSecondParts(params DateTimePart[] parts)
    {
        SecondParts = parts.ToList();
        Groups.Add(BuildSecondExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithFractionalParts(params DateTimePart[] parts)
    {
        FractionalParts = parts.ToList();
        Groups.Add(BuildFractionalExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithDesignatorParts(params DateTimePart[] parts)
    {
        DesignatorParts = parts.ToList();
        Groups.Add(BuildDesignatorExpression());
        return this;
    }
    internal DateTimeExpressionBuilder WithSeparatorParts(params DateTimeSeparatorItem[] separator)
    {
        SeparatorCount++;
        SeparatorParts = separator.ToList();
        Groups.Add(BuildSeparatorExpression(SeparatorCount));
        return this;

    }
    internal DateTimeExpressionBuilder WithCustomPart(string uniqueName, params string[] customExpressions)
    {
        Groups.Add(BuildCustomPartsExpression(uniqueName, customExpressions));
        return this;
    }
    internal DateTimeExpressionBuilder WithStartGroup(DateTimeBookEnds start)
    {
        StartGroup = FuzzyDateBookEndMap[start];
        return this;
    }
    internal DateTimeExpressionBuilder WithEndGroup(DateTimeBookEnds end)
    {
        EndGroup = FuzzyDateBookEndMap[end];
        return this;
    }
    internal string Parse()
    {
        List<string> charArray = DateTimeFormat.ToCharArray()
            .Select(e => e.ToString())
            .ToList();
        charArray.Add("END");
        string? part = null;
        for (int i = 0; i < charArray.Count; i++)
        {
            var c = charArray[i];
            if (part == null)
                part = c;
            else
            {
                var first = part.Substring(0, 1);
                if (c == first)
                    part = part + c;
                else
                {
                    part = FinishPart(part);
                    part = c;
                }
            }
            if (c == "END")
                break;
        }
        return BuildRegExString();
    }
    private string? FinishPart(string part)
    {
        if (Enum.TryParse<DateTimePart>(part, out DateTimePart result))
        {
            if (part.Contains("y"))
                WithYearParts(result);
            else if (part.Contains("M"))
                WithMonthParts(result);
            else if (part.Contains("d"))
                WithDayParts(result);
            else if (part.Contains("h", StringComparison.OrdinalIgnoreCase))
                WithHourParts(result);
            else if (part.Contains("m"))
                WithMinuteParts(result);
            else if (part.Contains("s"))
                WithSecondParts(result);
            else if (part.Contains("f", StringComparison.OrdinalIgnoreCase))
                WithFractionalParts(result);
            else if (part.Contains("t"))
                WithDesignatorParts(result);
            else
                throw new NotImplementedException("The string format character has not been implemented.");
        }
        else if (DateTimeSeparator.Find(part) != null)
        {
            var separator = DateTimeSeparator.Find(part);
            WithSeparatorParts(separator);
        }
        return null;
    }
    internal string BuildRegExString()
    {
        List<string> finalGroups = [];
        if (StartGroup != null)
            finalGroups = finalGroups.Prepend(StartGroup).ToList();
        if (Groups.Count > 0)
            finalGroups.AddRange(Groups);
        if (EndGroup != null)
            finalGroups = finalGroups.Append(EndGroup).ToList();
        return string.Join("", finalGroups.ToArray());
    }
}
