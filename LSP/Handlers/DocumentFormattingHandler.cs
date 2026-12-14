using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

public class DocumentFormattingHandler(BufferManager bufferManager) : DocumentFormattingHandlerBase
{
    private const string Indent = "    ";

    public override Task<TextEditContainer?> Handle(DocumentFormattingParams request, CancellationToken cancellationToken)
    {
        var buffer = bufferManager.GetBuffer(request.TextDocument.Uri);
        if (buffer is null)
            return Task.FromResult<TextEditContainer?>(null);

        var text = buffer.Document.Text;
        var formatted = Format(text);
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

    // Re-indents every line by its brace depth and removes trailing whitespace. Braces inside string literals
    // are counted as well, so the result is only as good as the code has no braces in strings.
    public static string Format(string text)
    {
        var output = new List<string>();
        var depth = 0;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ', '\t');
            var trimmed = line.TrimStart();

            if (trimmed.Length == 0)
            {
                output.Add(string.Empty);
                continue;
            }

            var leading = trimmed.StartsWith('}') ? Math.Max(depth - 1, 0) : depth;
            output.Add(string.Concat(Enumerable.Repeat(Indent, leading)) + SpaceBeforeBrace(trimmed));

            depth = Math.Max(depth + Opens(trimmed) - Closes(trimmed), 0);
        }

        return string.Join('\n', output);
    }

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
