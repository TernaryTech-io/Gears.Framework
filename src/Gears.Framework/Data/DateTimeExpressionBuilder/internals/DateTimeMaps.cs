using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gears.Data.Conversion.ExpressionBuilders;

internal static class DateTimeMaps
{
    private static readonly int CurrentYear = DateTime.Now.Year;
    private static int Pivot = 1900 + (CurrentYear - 2000) + 1;
    public static readonly Range MonthRange = new Range(1, 12);
    public static Range YearRange = new Range(1900, CurrentYear);
    public static Range Nineties = new Range(Pivot, 1999);
    public static Range Millenium = new Range(2000, CurrentYear);
    public static Range DefaultDayRange = new Range(1, 31);
    public static Dictionary<int, Range> MonthDayRangeMap = new()
    {
        {0, new Range(1,31)},
        {1, new Range(1,31)},
        {2, new Range(1,28)},
        {3, new Range(1,31)},
        {4, new Range(1,30)},
        {5, new Range(1,31)},
        {6, new Range(1,30)},
        {7, new Range(1,31)},
        {8, new Range(1,31)},
        {9, new Range(1,30)},
        {10, new Range(1,31)},
        {11, new Range(1,30)},
        {12, new Range(1,31)},
    };
    private static Dictionary<string, int> NumericMonthMap = new()
    {
        {"january", 1},
        {"february", 2},
        {"march", 3},
        {"april", 4},
        {"may", 5},
        {"june", 6},
        {"july", 7},
        {"august", 8},
        {"september", 9},
        {"october", 10},
        {"november", 11},
        {"december", 12},
    };
    public static int GetNumericMonth(string month)
    {
        if (int.TryParse(month, out int result))
            return result;
        foreach (var pair in NumericMonthMap)
        {
            if (pair.Key.Contains(month, StringComparison.InvariantCultureIgnoreCase))
                return pair.Value;
        }
        return 0;
    }
    public static Range GetDayRange(string month)
    {
        int numeric = GetNumericMonth(month);
        return numeric <= 12 && numeric > 0 ? MonthDayRangeMap[numeric] : MonthRange;
    }
    public static (int, Range) GetMonthAndRange(string month)
    {
        int numeric = GetNumericMonth(month);
        Range range = MonthDayRangeMap[numeric];
        return (numeric, range);
    }
}