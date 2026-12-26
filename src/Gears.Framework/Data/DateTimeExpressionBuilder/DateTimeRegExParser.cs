using System.Text.RegularExpressions;

namespace Gears.Data.Conversion.ExpressionBuilders;

public class DateTimeRegExParser : IDateTimeRegExParser
{
    internal DateTimeRegExParser(string name, string pattern, double weight, RegexOptions options = RegexOptions.IgnoreCase)
    {
        Pattern = pattern;
        Options = options;
        Name = name;
        Weight = weight;
    }
    public virtual bool Success { get => Matches != null && Matches.Any(m => m.Success); }
    public string Name { get; set; } = string.Empty;
    public string InputString { get; set; }
    public string Pattern { get; set; }
    public RegexOptions Options { get; set; } = RegexOptions.IgnoreCase;
    public MatchCollection? Matches { get; set; }
    public bool HasMatches { get => Matches != null && Matches.Count > 0; }
    public double Weight { get; set; }
    public DateTimeRegExParser WithInput(string input)
    {
        InputString = input;
        Matches = Regex.Matches(InputString, Pattern, Options);
        return this;
    }
    public static DateTimeRegExParser Create(string name, string pattern, double weight, RegexOptions options = RegexOptions.IgnoreCase)
    => new DateTimeRegExParser(name, pattern, weight, options);
}

public interface IDateTimeRegExParser
{
    bool Success { get => Matches != null && Matches.Any(m => m.Success); }
    string Name { get; set; }
    string InputString { get; set; }
    string Pattern { get; set; }
    RegexOptions Options { get; set; }
    MatchCollection? Matches { get; set; }
    bool HasMatches { get => Matches != null && Matches.Count > 0; }
    double Weight { get; set; }
    DateTimeRegExParser WithInput(string input);
}