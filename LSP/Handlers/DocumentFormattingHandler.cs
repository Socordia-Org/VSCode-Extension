using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

public class DocumentFormattingHandler(BufferManager bufferManager, IEditorConfigOptionsProvider options)
    : DocumentFormattingHandlerBase
{
    public override Task<TextEditContainer?> Handle(DocumentFormattingParams request, CancellationToken cancellationToken)
    {
        var buffer = bufferManager.GetBuffer(request.TextDocument.Uri);
        if (buffer is null)
            return Task.FromResult<TextEditContainer?>(null);

        var text = buffer.Document.Text;
        var formatted = Format(text, EditorFormattingOptions.From(options.GetOptions(request.TextDocument.Uri.GetFileSystemPath())));
        if (formatted == text)
            return Task.FromResult<TextEditContainer?>(new TextEditContainer());

        var lines = text.Split('\n');
        var endLine = lines.Length - 1;
        var endCharacter = lines[endLine].Length;

        var edit = new TextEdit
        {
            Range = new Range(0, 0, endLine, endCharacter),
            NewText = formatted
        };

        return Task.FromResult<TextEditContainer?>(new TextEditContainer(edit));
    }

    // Re-indents every line by its brace depth and removes trailing whitespace, using the file's .editorconfig. Braces
    // inside string literals are counted as well, so the result is only as good as the code has no braces in strings.
    public static string Format(string text, EditorFormattingOptions? formatting = null)
    {
        formatting ??= EditorFormattingOptions.Default;

        var lines = PlaceOpenBraces(text.Split('\n').Select(raw => TrimLine(raw, formatting)).ToList(), formatting);
        if (formatting.SpaceAroundOperators)
            lines = lines.Select(SpaceOperators).ToList();

        var output = new List<string>();
        var depth = 0;

        foreach (var trimmed in lines)
        {
            if (trimmed.Length == 0)
            {
                output.Add(string.Empty);
                continue;
            }

            var leading = trimmed.StartsWith('}') ? Math.Max(depth - 1, 0) : depth;
            output.Add(string.Concat(Enumerable.Repeat(formatting.IndentUnit, leading)) + SpaceBeforeBrace(trimmed));

            depth = Math.Max(depth + Opens(trimmed) - Closes(trimmed), 0);
        }

        var result = string.Join(formatting.NewLine, output);
        if (formatting.InsertFinalNewline && !result.EndsWith(formatting.NewLine, StringComparison.Ordinal))
            result += formatting.NewLine;

        return result;
    }

    // Binary operators, longest first so `==` is taken before `=`. A bare `<` or `>` is not listed, since it is also the
    // bracket of a generic type; `->`, `..` and `::` are not listed either, so they stay as written.
    private static readonly string[] BinaryOperators =
        ["==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=", "+", "-", "*", "/", "%", "="];

    // Puts one space on each side of every binary operator, so `1+3*4` reads `1 + 3 * 4`. Text inside string literals
    // and the rest of a `//` comment is copied unchanged. A `+` or `-` that carries a sign, as in `-1` or `x = -1`, stays
    // attached to its operand.
    private static string SpaceOperators(string line)
    {
        var output = new System.Text.StringBuilder();
        var index = 0;

        while (index < line.Length)
        {
            var current = line[index];

            if (current == '"' || current == '\'')
            {
                var end = FindClosingQuote(line, index);
                output.Append(line, index, end - index);
                index = end;
                continue;
            }

            if (current == '/' && index + 1 < line.Length && line[index + 1] == '/')
            {
                output.Append(line, index, line.Length - index);
                break;
            }

            var op = BinaryOperators.FirstOrDefault(candidate => string.CompareOrdinal(line, index, candidate, 0, candidate.Length) == 0);
            if (op is null || (op is "+" or "-" && IsSignPosition(output)))
            {
                output.Append(current);
                index++;
                continue;
            }

            TrimEnd(output);
            output.Append(' ').Append(op).Append(' ');
            index += op.Length;

            while (index < line.Length && line[index] == ' ')
                index++;
        }

        return output.ToString();
    }

    // The index just after a string or char literal that starts at `start`. An unterminated literal runs to the end.
    private static int FindClosingQuote(string line, int start)
    {
        var quote = line[start];
        var index = start + 1;

        while (index < line.Length)
        {
            if (line[index] == '\\')
                index += 2;
            else if (line[index] == quote)
                return index + 1;
            else
                index++;
        }

        return line.Length;
    }

    // A `+` or `-` is a sign when nothing before it can end an operand: at the start, after an operator, or after an
    // opening bracket or a comma.
    private static bool IsSignPosition(System.Text.StringBuilder output)
    {
        var before = output.ToString().TrimEnd();
        if (before.Length == 0)
            return true;

        var last = before[^1];
        return last is '(' or '[' or '{' or ',' or '=' or '+' or '-' or '*' or '/' or '%' or '<' or '>' or '!' or '&' or '|';
    }

    private static void TrimEnd(System.Text.StringBuilder output)
    {
        while (output.Length > 0 && output[^1] == ' ')
            output.Length--;
    }

    // Removes the line ending and, when the file asks for it, the trailing whitespace; the indentation is removed always.
    private static string TrimLine(string raw, EditorFormattingOptions formatting)
    {
        var line = formatting.TrimTrailingWhitespace ? raw.TrimEnd('\r', ' ', '\t') : raw.TrimEnd('\r');
        return line.TrimStart();
    }

    // Moves the opening brace of each block onto the line the setting asks for. A header whose category is listed gets
    // its brace on a line of its own; a lone brace whose header is not listed is joined back onto that header. Other
    // lines are left as they are.
    private static List<string> PlaceOpenBraces(List<string> lines, EditorFormattingOptions formatting)
    {
        var result = new List<string>(lines.Count);

        foreach (var line in lines)
        {
            if (line == "{" && result.Count > 0 && result[^1].Length > 0 && !IsBraceHeader(result[^1], formatting)
                && !EndsBlock(result[^1]))
            {
                result[^1] = result[^1] + " {";
                continue;
            }

            if (line.Length > 1 && line.EndsWith('{') && IsBraceHeader(line[..^1].TrimEnd(), formatting))
            {
                var header = line[..^1].TrimEnd();
                result.Add(header);
                result.Add("{");
                continue;
            }

            result.Add(line);
        }

        return result;
    }

    // True when the header's block takes its brace on a line of its own under the setting.
    private static bool IsBraceHeader(string header, EditorFormattingOptions formatting)
    {
        var category = CategoryOf(header);
        return category is not null && formatting.NewLineBeforeOpenBrace.HasFlag(category.Value);
    }

    // The kind of block a header opens. A line that is not a declaration or a statement header has no category.
    private static BraceLines? CategoryOf(string header)
    {
        if (header.Length == 0 || header.EndsWith(';') || header.EndsWith('}'))
            return null;

        var words = header.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        if (words.Contains("func", StringComparer.Ordinal) || words.Contains("macro", StringComparer.Ordinal))
            return BraceLines.Functions;

        if (words.Any(word => DeclarationKeywords.Contains(word, StringComparer.Ordinal)))
            return BraceLines.Types;

        if (words.Length > 0 && ControlKeywords.Contains(words[0], StringComparer.Ordinal))
            return BraceLines.ControlBlocks;

        return null;
    }

    private static readonly string[] ControlKeywords = ["if", "else", "for", "while", "loop", "match", "try", "catch", "switch"];

    // A line that closes a block cannot be the header of a new one, so a brace after it is not joined to it.
    private static bool EndsBlock(string line) => line.EndsWith('}');

    // A declaration opens its body directly after its name, so exactly one space stands between the two:
    // `class Point{` becomes `class Point {`. A statement keeps its own spacing, because `if (x) {` is written as is.
    private static string SpaceBeforeBrace(string line)
    {
        if (!line.EndsWith('{'))
            return line;

        var head = line[..^1].TrimEnd();

        if (!IsDeclarationHead(head))
            return line;

        return head + " {";
    }

    // True when the line ends with the name of a declaration and names a keyword that declares a type or a body.
    private static bool IsDeclarationHead(string head)
    {
        if (head.Length == 0)
            return false;

        var last = head[^1];
        if (!char.IsLetterOrDigit(last) && last != '_')
            return false;

        return head.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Any(word => DeclarationKeywords.Contains(word, StringComparer.Ordinal));
    }

    private static readonly string[] DeclarationKeywords =
    [
        "class", "struct", "interface", "enum", "union", "mixin", "bitfield", "type", "unit", "unit_group",
        "delegate", "implement"
    ];

    private static int Opens(string line) => line.Count(c => c == '{');

    private static int Closes(string line) => line.Count(c => c == '}');

    protected override DocumentFormattingRegistrationOptions CreateRegistrationOptions(DocumentFormattingCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentFormattingRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}
