using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Completes an import path one segment at a time. `import |` offers the first segment of every module and namespace,
// `import My.|` offers the next segment, and `import My.Li|` narrows the next segment without ever showing a dot in
// the label itself. Behind a complete path the next level is offered and inserted with its dot.
public static class ModuleCompletion
{
    private static readonly Regex ModuleDeclaration = new(
        @"^\s*module\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // True as soon as the line the caret is on is an import declaration, wherever the caret sits on that line. The
    // caller then offers module segments only, so an import line never shows types, locals or functions.
    public static bool IsImportLine(string text, Position position)
    {
        var before = PrefixAt(text, position, out _, out _).TrimStart();
        if (!before.StartsWith("import", StringComparison.Ordinal))
            return false;

        var rest = before["import".Length..];

        // `important` is an identifier, not the import keyword followed by a path.
        return rest.Length == 0 || !TextSearch.IsIdentifierPart(rest[0]);
    }

    public static IEnumerable<CompletionItem> GetItems(string text, Position position,
        IEnumerable<CompilationUnit> units, IEnumerable<string> assemblies)
    {
        var map = NamespaceMap.From(Modules(text, units, assemblies));
        var before = PrefixAt(text, position, out var line, out var lineStart);
        var path = PathOf(line, out var pathStart);

        // The caret is behind the semicolon, so the path is complete and the next level follows it.
        if (before.Contains(';'))
            return NextLevel(map, path, lineStart + pathStart + path.Length, text);

        var typed = TypedPath(before);
        if (typed is null)
            return [];

        var lastDot = typed.LastIndexOf('.');
        var parent = lastDot >= 0 ? typed[..lastDot] : string.Empty;
        var partial = lastDot >= 0 ? typed[(lastDot + 1)..] : typed;

        return map.Resolve(parent)
            .Where(segment => segment.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
            .OrderBy(segment => segment, StringComparer.Ordinal)
            .Select(segment => Segment(segment, parent, null));
    }

    // The namespaces and modules an import may name: the modules of the open documents, the namespace of the current
    // document even while it fails to parse, and the namespaces of the referenced libraries.
    private static IEnumerable<string> Modules(string text, IEnumerable<CompilationUnit> units,
        IEnumerable<string> assemblies)
    {
        var modules = new HashSet<string>(StringComparer.Ordinal);

        if (ModuleDeclaration.Match(text) is { Success: true } match)
            modules.Add(match.Groups[1].Value);

        foreach (var unit in units)
        {
            if (ModuleNames.Of(unit) is { Length: > 0 } module)
                modules.Add(module);
        }

        foreach (var ns in Utils.KnownNamespaces(assemblies))
            modules.Add(ns);

        return modules;
    }

    // The segments below the completed path, inserted as `.segment` at the end of the path so the statement keeps
    // its semicolon.
    private static IEnumerable<CompletionItem> NextLevel(NamespaceMap map, string path, int insertAt, string text)
    {
        if (path.Length == 0)
            return [];

        var position = PositionAt(text, insertAt);

        return map.Resolve(path)
            .OrderBy(segment => segment, StringComparer.Ordinal)
            .Select(segment => Segment(segment, path, new TextEdit
            {
                NewText = "." + segment,
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(position, position)
            }));
    }

    // The path segments typed before the caret, or null when the caret already left the path.
    private static string? TypedPath(string before)
    {
        var trimmed = before.TrimStart();
        if (!trimmed.StartsWith("import", StringComparison.Ordinal))
            return null;

        var rest = trimmed["import".Length..];
        if (rest.Any(c => !IsPathChar(c)))
            return null;

        return rest.Trim();
    }

    // The path the line declares, such as "System.Text" for `import System.Text;`, and where it starts in the line.
    private static string PathOf(string line, out int start)
    {
        start = 0;

        var keyword = line.IndexOf("import", StringComparison.Ordinal);
        if (keyword < 0)
            return string.Empty;

        var index = keyword + "import".Length;
        while (index < line.Length && (line[index] == ' ' || line[index] == '\t'))
            index++;

        start = index;
        while (index < line.Length && (char.IsLetterOrDigit(line[index]) || line[index] is '_' or '.'))
            index++;

        return line[start..index];
    }

    private static bool IsPathChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or ' ' or '\t';

    private static CompletionItem Segment(string segment, string parent, TextEdit? edit) => new()
    {
        Label = segment,
        Kind = CompletionItemKind.Module,
        Detail = parent.Length > 0 ? $"{parent}.{segment}" : segment,
        LabelDetails = new CompletionItemLabelDetails { Detail = "module" },
        TextEdit = edit is null ? null : (TextEditOrInsertReplaceEdit)edit
    };

    // The text of the caret's line up to the caret, the whole line, and where the line starts. A completion request
    // can arrive before the change notification for the text it describes, so the line and the column are clamped.
    private static string PrefixAt(string text, Position position, out string line, out int lineStart)
    {
        var lines = text.Split('\n');
        var index = Math.Clamp(position.Line, 0, lines.Length - 1);

        lineStart = 0;
        for (var previous = 0; previous < index; previous++)
            lineStart += lines[previous].Length + 1;

        line = lines[index].TrimEnd('\r');
        return line[..Math.Clamp(position.Character, 0, line.Length)];
    }

    private static Position PositionAt(string text, int offset)
    {
        var line = 0;
        var character = 0;

        for (var index = 0; index < offset && index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                line++;
                character = 0;
            }
            else if (text[index] != '\r')
            {
                character++;
            }
        }

        return new Position(line, character);
    }
}
