using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using Socordia.Formatting;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Formats only the lines the editor selects. The depth at the start of the selection is taken from the braces that are
// still open above it, so the selected lines are indented as they would be in the whole document.
public class DocumentRangeFormattingHandler(BufferManager bufferManager, IEditorConfigOptionsProvider options, FeatureSettings features)
    : DocumentRangeFormattingHandlerBase
{
    public override Task<TextEditContainer?> Handle(DocumentRangeFormattingParams request, CancellationToken cancellationToken)
    {
        if (!features.RangeFormatting)
            return Task.FromResult<TextEditContainer?>(null);

        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<TextEditContainer?>(null);

        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<TextEditContainer?>(null);

        var text = buffer.Document.Text.ToString();
        var lines = text.Split('\n');
        var first = Math.Clamp(request.Range.Start.Line, 0, lines.Length - 1);
        var last = Math.Clamp(request.Range.End.Line, first, lines.Length - 1);

        var before = string.Join('\n', lines.Take(first));
        var selected = string.Join('\n', lines.Skip(first).Take(last - first + 1));
        var formatting = EditorFormattingOptions.From(options.GetOptions(uri.GetFileSystemPath()));

        var depth = OpenBraces(before);
        var formatted = DocumentFormattingHandler.FormatFrom(selected, depth, formatting);
        if (formatted == selected)
            return Task.FromResult<TextEditContainer?>(new TextEditContainer());

        var edit = new TextEdit
        {
            Range = new Range(first, 0, last, lines[last].TrimEnd('\r').Length),
            NewText = formatted
        };

        return Task.FromResult<TextEditContainer?>(new TextEditContainer(edit));
    }

    // Brace depth at the end of the text, ignoring braces in strings and comments.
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

    protected override DocumentRangeFormattingRegistrationOptions CreateRegistrationOptions(
        DocumentRangeFormattingCapability capability, ClientCapabilities clientCapabilities)
    {
        return new DocumentRangeFormattingRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}