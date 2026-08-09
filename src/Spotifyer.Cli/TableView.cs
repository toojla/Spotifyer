namespace Spotifyer.Cli;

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