using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gears.Data.Conversion.ExpressionBuilders;

public enum DateTimeItemType
{
    Day,
    Month,
    Year,
    Hour,
    Minute,
    Second,
    Fractional,
    Designator
}
public enum DateTimeBookEnds
{
    Start,
    StartNoDigit,
    End,
    EndNoDigit
}
public enum DateTimePart
{
    yyyy,
    yy,
    MFuzzy,
    MMMM,
    MMM,
    MM,
    M,
    dddd,
    ddd,
    dd,
    d,
    dFuzzy,
    h,
    hh,
    m,
    mm,
    s,
    ss,
    f,
    F,
    t,
    tt,
    /*--Needs Implemented--*/
    T, //Indicates Time Format
    K, //TimeZone
    z, //Hours offset
    zz, //Hours offeset, leading zero
    zzz, //Hours & Minutes Offset
    g, //Common Era
    gg
}
public enum DateTimeSeparators
{
    Hyphen,
    Slash,
    Space,
    Period,
    Colon,
    None,
    Default,
    Fuzzy
}