using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using Socordia.Formatting;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Re-indents the line the editor is on after a closing brace or a semicolon is typed, so the indentation follows the
// block as it is written. The line is formatted at the depth the braces above it give.
public class OnTypeFormattingHandler(BufferManager bufferManager, IEditorConfigOptionsProvider options, FeatureSettings features)
    : DocumentOnTypeFormattingHandlerBase
{
    public override Task<TextEditContainer?> Handle(DocumentOnTypeFormattingParams request, CancellationToken cancellationToken)
    {
        if (!features.OnTypeFormatting)
            return Task.FromResult<TextEditContainer?>(null);

        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<TextEditContainer?>(null);

        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<TextEditContainer?>(null);

        var lines = buffer.Document.Text.ToString().Split('\n');
        var line = Math.Clamp(request.Position.Line, 0, lines.Length - 1);
        var original = lines[line].TrimEnd('\r');

        var before = string.Join('\n', lines.Take(line));
        var depth = OpenBraces(before);
        var formatting = EditorFormattingOptions.From(options.GetOptions(uri.GetFileSystemPath()));
        var formatted = DocumentFormattingHandler.FormatFrom(original, depth, formatting);

        if (formatted == original)
            return Task.FromResult<TextEditContainer?>(new TextEditContainer());

        var edit = new TextEdit
        {
            Range = new Range(line, 0, line, original.Length),
            NewText = formatted
        };

        return Task.FromResult<TextEditContainer?>(new TextEditContainer(edit));
    }

    // Brace depth at the end of the text, ignoring braces after a line comment.
    private static int OpenBraces(string text)
    {
        var depth = 0;
        foreach (var line in text.Split('\n'))
        {
            var code = line.Contains("//", StringComparison.Ordinal) ? line[..line.IndexOf("//", StringComparison.Ordinal)] : line;
            depth = Math.Max(depth + code.Count(c => c == '{') - code.Count(c => c == '}'), 0);
        }

        return depth;
    }

    protected override DocumentOnTypeFormattingRegistrationOptions CreateRegistrationOptions(
        DocumentOnTypeFormattingCapability capability, ClientCapabilities clientCapabilities)
    {
        return new DocumentOnTypeFormattingRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            FirstTriggerCharacter = "}",
            MoreTriggerCharacter = new Container<string>(";")
        };
    }
}