namespace Spotifyer.Cli;

/// <summary>Small helpers for tidy, dependency-free table output.</summary>
public static class ConsoleOutput
{
    public static void Error(string message)
    {
        var prev = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Error.WriteLine(message);
        Console.ForegroundColor = prev;
    }

    public static void Warn(string message)
    {
        var prev = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine(message);
        Console.ForegroundColor = prev;
    }

    /// <summary>Render rows as an aligned text table. Columns inferred from header count.</summary>
    public static void Table(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        var widths = new int[headers.Count];
        for (var c = 0; c < headers.Count; c++)
            widths[c] = headers[c].Length;
        foreach (var row in rows)
            for (var c = 0; c < headers.Count && c < row.Length; c++)
                widths[c] = Math.Max(widths[c], row[c]?.Length ?? 0);

        WriteRow(headers.ToArray(), widths);
        Console.WriteLine(string.Join("-+-", widths.Select(w => new string('-', w))));
        foreach (var row in rows)
            WriteRow(row, widths);
    }

    private static void WriteRow(string[] cells, int[] widths)
    {
        var padded = new string[widths.Length];
        for (var c = 0; c < widths.Length; c++)
        {
            var value = c < cells.Length ? cells[c] ?? "" : "";
            padded[c] = value.PadRight(widths[c]);
        }
        Console.WriteLine(string.Join(" | ", padded));
    }
}