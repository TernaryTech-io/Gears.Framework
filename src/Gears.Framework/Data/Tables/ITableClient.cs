namespace Gears.Data.Tables;

/// <summary>A table behind an API: a spreadsheet's sheet.</summary>
/// <param name="Name">Its name: what <see cref="ITableClient"/>'s other calls take.</param>
/// <param name="Columns">How many columns it has, when listing them says so.</param>
/// <param name="Comment">What it's for, if the API says so.</param>
public sealed record TableInfo(string Name, int? Columns = null, string? Comment = null);

/// <summary>What a table column's values are, as its API gives them.</summary>
public enum TableValueType
{
    /// <summary>Text (<see cref="string"/>), and columns whose values are of several types.</summary>
    Text,
    /// <summary>Whole numbers.</summary>
    Integer,
    /// <summary>Numbers with decimals.</summary>
    Decimal,
    /// <summary>Yes or no.</summary>
    Boolean,
    /// <summary>Dates without a time.</summary>
    Date,
    /// <summary>Times without a date.</summary>
    Time,
    /// <summary>Dates with a time.</summary>
    DateTime
}

/// <summary>A row: where it is in its table, and its values by column name.</summary>
/// <param name="Number">
/// Its number in its table, as the API addresses it (a sheet's own row number, so the first row
/// under a header in row 1 is 2). Rows below a deleted one move up.
/// </param>
/// <param name="Values">Its values by column name, ignoring case: text, numbers, <see cref="bool"/>, <see cref="DateTime"/> or <see langword="null"/>.</param>
public sealed record TableRow(long Number, IReadOnlyDictionary<string, object?> Values)
{
    /// <summary>A column's value; <see langword="null"/> when it's empty or there's no such column.</summary>
    public object? this[string column] => Values.GetValueOrDefault(column);
}

/// <summary>A table's columns, in order, and its rows.</summary>
/// <param name="Columns">The column names.</param>
/// <param name="Rows">The rows with a value in at least one column, in the table's order.</param>
public sealed record TableData(IReadOnlyList<string> Columns, IReadOnlyList<TableRow> Rows);

/// <summary>
/// Tables behind an API that has no database: a spreadsheet's sheets. A connector implements it, and
/// <see cref="ApiDataSource{TData, TRecord}"/> reads and writes records through it.
/// </summary>
/// <remarks>
/// Values are .NET values both ways. Rows are addressed by number, which holds only until rows
/// above are deleted or inserted, so callers read a table just before they change it. An error the
/// person can act on (no access, no such sheet) is an exception with a message that says so.
/// </remarks>
public interface ITableClient
{
    /// <summary>The tables there are.</summary>
    Task<IReadOnlyList<TableInfo>> ListAsync(CancellationToken token = default);

    /// <summary>A table's columns and rows.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task<TableData> ReadAsync(string table, CancellationToken token = default);

    /// <summary>Adds rows after the table's last one.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="rows">Each row's values by column name. Columns not named are left empty.</param>
    /// <param name="token">A token to cancel the operation.</param>
    /// <returns>The new rows' numbers, in the order given.</returns>
    Task<IReadOnlyList<long>> AppendAsync(string table, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, CancellationToken token = default);

    /// <summary>Changes cells: only the columns each row names, so the others (formulas among them) are left as they are.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="rows">The rows to change, by number, with their new values.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task UpdateAsync(string table, IReadOnlyList<TableRow> rows, CancellationToken token = default);

    /// <summary>Deletes rows by number, as they're numbered before the call. Rows below move up.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="rows">The rows' numbers, in any order.</param>
    /// <param name="token">A token to cancel the operation.</param>
    Task DeleteAsync(string table, IReadOnlyList<long> rows, CancellationToken token = default);
}

/// <summary>
/// Opens the client a connection is for. The application registers one: Gears registers its
/// connectors' (<see cref="DatabaseSettings"/>' connection string names the connector and its settings).
/// </summary>
public interface ITableClientFactory
{
    /// <summary>The client for <paramref name="connectionString"/>.</summary>
    /// <exception cref="InvalidOperationException">Nothing here opens that connection.</exception>
    ITableClient Open(string connectionString);
}
