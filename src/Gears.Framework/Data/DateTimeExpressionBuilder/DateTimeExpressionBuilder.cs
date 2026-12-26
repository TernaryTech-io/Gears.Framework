namespace Gears.Data.Conversion.ExpressionBuilders;

public partial class DateTimeExpressionBuilder
{
    public DateTimeExpressionBuilder(string dateTimeFormat)
    {
        _dateTimeFormat = dateTimeFormat;
    }
    private readonly string _dateTimeFormat;
    private string? _regExString { get; set; }
    public string? RegExString => _regExString;
    public string DateTimeFormat => _dateTimeFormat;
    public static DateTimeExpressionBuilder Create(string dateTimeFormat) => new DateTimeExpressionBuilder(dateTimeFormat);
    public string BuildRegEx() => Parse();   
}