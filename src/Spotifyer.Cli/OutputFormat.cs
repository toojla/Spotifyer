using System.Text.Json;

namespace Spotifyer.Cli;

public enum OutputFormat { Table, Json, Csv }

/// <summary>
/// One renderable tabular section of a response. Caption/footnotes/empty-message are
/// table-mode chrome; csv keeps only captions (as comment rows) so output stays machine-clean.
/// </summary>
public sealed record TableView(
    string? Caption,
    string[] Headers,
    IReadOnlyList<string[]> Rows,
    string? Footnote = null,
    string? WarnFootnote = null,
    string? EmptyMessage = null);

/// <summary>
/// Renders a response DTO in the requested format. Json serializes the raw API DTO (so the
/// JSON shape IS the API contract, per command, for free); table and csv share one projection
/// to TableViews. Commands with rich human layouts pass customTable to replace the generic
/// table rendering while keeping the same csv projection.
/// </summary>
public static class OutputRenderer
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static void Render<T>(
        OutputFormat format,
        T dto,
        Func<T, IReadOnlyList<TableView>> project,
        Action<T>? customTable = null)
    {
        switch (format)
        {
            case OutputFormat.Json:
                Console.WriteLine(JsonSerializer.Serialize(dto, JsonOptions));
                return;
            case OutputFormat.Csv:
                RenderCsv(project(dto));
                return;
            default:
                if (customTable is not null)
                    customTable(dto);
                else
                    RenderTables(project(dto));
                return;
        }
    }

    private static void RenderTables(IReadOnlyList<TableView> views)
    {
        for (var i = 0; i < views.Count; i++)
        {
            if (i > 0)
                Console.WriteLine();
            var view = views[i];
            if (view.Caption is string caption)
                Console.WriteLine(caption);
            if (view.Rows.Count == 0)
            {
                Console.WriteLine(view.EmptyMessage ?? "  (none)");
                continue;
            }
            ConsoleOutput.Table(view.Headers, view.Rows);
            if (view.Footnote is string footnote)
                Console.WriteLine(footnote);
            if (view.WarnFootnote is string warn)
                ConsoleOutput.Warn(warn);
        }
    }

    private static void RenderCsv(IReadOnlyList<TableView> views)
    {
        var multi = views.Count > 1;
        for (var i = 0; i < views.Count; i++)
        {
            if (i > 0)
                Console.WriteLine();
            if (multi && views[i].Caption is string caption)
                Console.WriteLine($"# {caption}");
            Console.WriteLine(CsvLine(views[i].Headers));
            foreach (var row in views[i].Rows)
                Console.WriteLine(CsvLine(row));
        }
    }

    public static string CsvLine(IReadOnlyList<string?> cells) => string.Join(",", cells.Select(CsvField));

    /// <summary>RFC 4180: quote when the value contains comma, quote, or newline; double embedded quotes.</summary>
    public static string CsvField(string? value)
    {
        value ??= "";
        return value.IndexOfAny([',', '"', '\n', '\r']) < 0
            ? value
            : $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
