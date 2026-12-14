namespace Socordia.LSP.Configuration;

// The kinds of block whose opening brace can be placed on a line of its own.
[Flags]
public enum BraceLines
{
    None = 0,
    Types = 1,
    Functions = 2,
    ControlBlocks = 4,
    All = Types | Functions | ControlBlocks
}

// The formatting settings of a file, read from its .editorconfig. The defaults are the formatter's built-in style, so a
// file without an .editorconfig is formatted as before.
public sealed record EditorFormattingOptions(
    string IndentUnit,
    bool TrimTrailingWhitespace,
    string NewLine,
    bool InsertFinalNewline,
    BraceLines NewLineBeforeOpenBrace = BraceLines.None,
    bool SpaceAroundOperators = false)
{
    public static readonly EditorFormattingOptions Default = new("    ", true, "\n", false, BraceLines.None, false);

    // Reads the standard editorconfig keys. An unknown or malformed value keeps the default for that key.
    public static EditorFormattingOptions From(IReadOnlyDictionary<string, string> values)
    {
        var indentUnit = Default.IndentUnit;
        var indentStyle = Value(values, "indent_style");
        var indentSize = Value(values, "indent_size");
        var tabWidth = Value(values, "tab_width");

        if (string.Equals(indentStyle, "tab", StringComparison.OrdinalIgnoreCase))
            indentUnit = "\t";
        else if (string.Equals(indentStyle, "space", StringComparison.OrdinalIgnoreCase)
                 && ParseWidth(indentSize ?? tabWidth) is { } spaces)
            indentUnit = new string(' ', spaces);

        var trim = Default.TrimTrailingWhitespace;
        if (bool.TryParse(Value(values, "trim_trailing_whitespace"), out var parsedTrim))
            trim = parsedTrim;

        var newLine = Default.NewLine;
        var eol = Value(values, "end_of_line");
        if (string.Equals(eol, "crlf", StringComparison.OrdinalIgnoreCase))
            newLine = "\r\n";
        else if (string.Equals(eol, "lf", StringComparison.OrdinalIgnoreCase))
            newLine = "\n";

        var finalNewline = Default.InsertFinalNewline;
        if (bool.TryParse(Value(values, "insert_final_newline"), out var parsedFinal))
            finalNewline = parsedFinal;

        var braces = ParseBraceLines(Value(values, BraceKey));

        var spaceOperators = Default.SpaceAroundOperators;
        if (bool.TryParse(Value(values, OperatorSpaceKey), out var parsedSpace))
            spaceOperators = parsedSpace;

        return new EditorFormattingOptions(indentUnit, trim, newLine, finalNewline, braces, spaceOperators);
    }

    // The editorconfig key that puts a space on both sides of a binary operator, as in `1 + 3 * 4`.
    public const string OperatorSpaceKey = "socordia_space_around_operators";

    // `none` (the default), `all`, or a comma list of categories. Unknown names are ignored.
    public static BraceLines ParseBraceLines(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return BraceLines.None;

        if (string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
            return BraceLines.All;

        var result = BraceLines.None;
        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            result |= part.ToLowerInvariant() switch
            {
                "types" => BraceLines.Types,
                "functions" => BraceLines.Functions,
                "control_blocks" => BraceLines.ControlBlocks,
                _ => BraceLines.None
            };
        }

        return result;
    }

    // The editorconfig key of the brace placement. Its value names the categories that open on a line of their own.
    public const string BraceKey = "socordia_new_line_before_open_brace";

    private static string? Value(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value.Trim() : null;

    private static int? ParseWidth(string? raw) =>
        int.TryParse(raw, out var width) && width is > 0 and <= 16 ? width : null;
}
