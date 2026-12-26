using Microsoft.Extensions.Logging;
using Gears.Data.Conversion;
using Gears.Data.Conversion.Providers;

namespace Gears.Data.Csv.Tests;

// A CSV file holds one record type, so the provider is registered for the record class itself.

public enum Category
{
    Hardware,
    Software
}

public class CsvProduct : RecordBase
{
    [DbColumn("Name")]
    public string Name { get; set; } = string.Empty;

    [DbColumn("Price")]
    public decimal Price { get; set; }

    [DbColumn("Qty")]
    public int Quantity { get; set; }

    [DbColumn("Category")]
    public Category Category { get; set; }

    [DbColumn("Released")]
    public DateTime Released { get; set; }

    [DbColumn("Active")]
    public bool Active { get; set; }

    [DbColumn("Margin")]
    [ConversionProvider(ConversionProviderType = typeof(PercentDataTypeConverter))]
    public double Margin { get; set; }

    /// <summary>Read by position (the eighth column) rather than by header.</summary>
    [DbColumn(7)]
    public string? Notes { get; set; }

    /// <summary>Not a column: no <see cref="DbColumnAttribute"/>.</summary>
    public string Computed => $"{Name} x{Quantity}";
}

public class ProductCsv : CsvDataSource<CsvProduct>
{
    public ProductCsv(DatabaseSettings settings, ILogger logger, CsvDatabaseWrapper<CsvProduct> database)
        : base(settings, logger, database)
    {
    }
}

public class ProductCsvProvider : CsvDataSourceProvider<CsvProduct>
{
    public ProductCsvProvider(ILogger<ProductCsvProvider> logger, CsvDataSourceFactory factory)
        : base(logger, factory)
    {
    }
}
