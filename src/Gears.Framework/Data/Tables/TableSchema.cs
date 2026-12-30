using System.Globalization;

namespace Gears.Data.Tables;

/// <summary>A column, as its values show it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Type">What its values are.</param>
/// <param name="Nullable">Whether a row has no value in it (or there are no rows to tell by).</param>
/// <param name="Unique">Whether every row has a value, and no two the same (ignoring case).</param>
public sealed record TableColumn(string Name, TableValueType Type, bool Nullable, bool Unique);

/// <summary>What a table's columns are, worked out from its values: an API's tables declare no types.</summary>
public static class TableSchema
{
    /// <summary>
    /// The stored name of the key property of a table with no key column of its own: the row's
    /// number (<see cref="TableRow.Number"/>). No column is named this.
    /// </summary>
    public const string RowNumber = "$row";

    /// <summary>Each column's type, whether it can be empty, and whether its values tell its rows apart.</summary>
    public static IReadOnlyList<TableColumn> Describe(TableData data)
    {
        List<TableColumn> columns = [];
        foreach (var name in data.Columns)
        {
            TableValueType? type = null;
            var empty = data.Rows.Count == 0;
            var unique = data.Rows.Count > 0;
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (var row in data.Rows)
            {
                var value = row[name];
                if (IsEmpty(value))
                {
                    empty = true;
                    unique = false;
                    continue;
                }
                type = type is { } known ? Merge(known, TypeOf(value!)) : TypeOf(value!);
                unique = unique && seen.Add(Convert.ToString(value, CultureInfo.InvariantCulture)!.Trim());
            }
            columns.Add(new TableColumn(name, type ?? TableValueType.Text, empty, unique));
        }
        return columns;
    }

    /// <summary>
    /// The column that identifies the table's rows: a column named as an id (<c>Id</c>, <c>Order ID</c>,
    /// <c>customer_id</c>, <c>Key</c>) whose values are all there and all different, the first of
    /// them when there are several. Only text and whole numbers do. <see langword="null"/> when
    /// there's none: its rows are told apart by <see cref="RowNumber"/>.
    /// </summary>
    /// <param name="table">The table's name: its own id (<c>CustomerId</c> of <c>Customers</c>) is taken before another's.</param>
    /// <param name="columns">Its columns, as <see cref="Describe"/> has them.</param>
    public static TableColumn? KeyOf(string table, IReadOnlyList<TableColumn> columns)
    {
        var subject = Letters(table);
        return columns.Where(c => c is { Unique: true, Type: TableValueType.Text or TableValueType.Integer })
            .Select(c => (Column: c, Rank: Rank(c.Name, subject)))
            .Where(c => c.Rank > 0).OrderByDescending(c => c.Rank).Select(c => c.Column).FirstOrDefault();
    }

    /// <summary>Whether a cell has nothing in it.</summary>
    public static bool IsEmpty(object? value) => value is null || value is string text && string.IsNullOrWhiteSpace(text);

    /// <summary>
    /// The columns a header row names, by position: names trimmed, a repeated one numbered
    /// (<c>Name</c>, <c>Name2</c>), and cells with no name left out.
    /// </summary>
    public static IReadOnlyList<(string Name, int Index)> Header(IEnumerable<object?> cells)
    {
        List<(string, int)> columns = [];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = -1;
        foreach (var cell in cells)
        {
            index++;
            if (IsEmpty(cell))
                continue;
            var name = string.Join(' ', Convert.ToString(cell, CultureInfo.InvariantCulture)!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var unique = name;
            for (var i = 2; !taken.Add(unique); i++)
                unique = $"{name}{i}";
            columns.Add((unique, index));
        }
        return columns;
    }

    private static int Rank(string name, string subject)
    {
        var letters = Letters(name);
        if (letters is "id")
            return 4;
        var isId = letters.EndsWith("id", StringComparison.Ordinal)
            // "Paid" and "Valid" end in id too: an id is a word of its own.
            && (name.EndsWith("ID", StringComparison.Ordinal) || name.EndsWith("Id", StringComparison.Ordinal)
                || name.Length > 2 && !char.IsLetter(name[^3]));
        if (isId && subject.Length > 0 && subject.StartsWith(letters[..^2], StringComparison.Ordinal))
            return 3;
        return letters is "key" or "guid" or "uuid" ? 2 : 0;
    }

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static TableValueType TypeOf(object value) => value switch
    {
        bool => TableValueType.Boolean,
        TimeOnly or TimeSpan => TableValueType.Time,
        DateOnly => TableValueType.Date,
        DateTime date => date.TimeOfDay == TimeSpan.Zero ? TableValueType.Date : TableValueType.DateTime,
        decimal number => decimal.Truncate(number) == number && Math.Abs(number) <= long.MaxValue ? TableValueType.Integer : TableValueType.Decimal,
        double number => Math.Truncate(number) == number && Math.Abs(number) < 9e15 ? TableValueType.Integer : TableValueType.Decimal,
        sbyte or byte or short or ushort or int or uint or long => TableValueType.Integer,
        _ => TableValueType.Text
    };

    private static TableValueType Merge(TableValueType a, TableValueType b)
        => a == b ? a : (a, b) switch
        {
            (TableValueType.Integer, TableValueType.Decimal) or (TableValueType.Decimal, TableValueType.Integer) => TableValueType.Decimal,
            (TableValueType.Date, TableValueType.DateTime) or (TableValueType.DateTime, TableValueType.Date) => TableValueType.DateTime,
            _ => TableValueType.Text
        };
}
