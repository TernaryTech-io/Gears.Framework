namespace Gears.Data.Spreadsheet.Tests;

public class ExcelNumberFormatTests
{
    [Theory]
    [InlineData("int", "0")]
    [InlineData("BIGINT", "0")]
    [InlineData("int unsigned", "0")]
    [InlineData("decimal(18,2)", "#,##0.00")]
    [InlineData("numeric(10, 4)", "#,##0.0000")]
    [InlineData("decimal(18)", "#,##0")]
    [InlineData("decimal", "#,##0.00")]
    [InlineData("money", "#,##0.00")]
    [InlineData("double precision", "General")]
    [InlineData("nvarchar(50)", "@")]
    [InlineData("varchar(max)", "@")]
    [InlineData("character varying(255)", "@")]
    [InlineData("uniqueidentifier", "@")]
    [InlineData("date", "yyyy-mm-dd")]
    [InlineData("datetime2", "yyyy-mm-dd hh:mm:ss")]
    [InlineData("datetime2(7)", "yyyy-mm-dd hh:mm:ss.000")]
    [InlineData("timestamp(3) with time zone", "yyyy-mm-dd hh:mm:ss.000")]
    [InlineData("time(0)", "hh:mm:ss")]
    [InlineData("interval", "[h]:mm:ss")]
    [InlineData("general", "General")]
    // Excel formats pass through as written.
    [InlineData("0.0%", "0.0%")]
    [InlineData("$#,##0.00;($#,##0.00)", "$#,##0.00;($#,##0.00)")]
    [InlineData("dd-mmm-yy", "dd-mmm-yy")]
    [InlineData("yyyy", "yyyy")]
    public void FromTypeName_TranslatesDatabaseTypes_AndKeepsExcelFormats(string typeName, string expected)
        => Assert.Equal(expected, ExcelNumberFormat.FromTypeName(typeName));

    [Theory]
    [InlineData("bit")]
    [InlineData("varbinary(16)")]
    [InlineData("geography")]
    [InlineData("")]
    public void FromTypeName_ReturnsNull_ForTypesWithoutAFormat(string typeName)
        => Assert.Null(ExcelNumberFormat.FromTypeName(typeName));

    [Fact]
    public void TypeNameFormats_OverrideTheTranslation()
    {
        var options = new SpreadsheetOptions();
        options.TypeNameFormats["money"] = "$#,##0.00";
        var map = SheetMap.Create(typeof(Priced), new NamingSettings(), options);
        Assert.Equal("$#,##0.00", map.Columns.Single(c => c.Header == nameof(Priced.Amount)).NumberFormat);
        Assert.Equal("#,##0.000", map.Columns.Single(c => c.Header == nameof(Priced.Rate)).NumberFormat);
        Assert.Equal("@", map.Columns.Single(c => c.Header == nameof(Priced.Code)).NumberFormat);
    }

    private sealed class Priced : RecordBase
    {
        [DbColumn(TypeName = "money")]
        public decimal Amount { get; set; }

        [DbColumn(TypeName = "decimal(9,3)")]
        public decimal Rate { get; set; }

        [DbColumn(TypeName = "bit")]
        public string Code { get; set; } = string.Empty;
    }
}
