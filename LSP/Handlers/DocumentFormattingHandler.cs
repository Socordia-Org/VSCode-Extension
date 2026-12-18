using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Configuration;
using Socordia.Formatting;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

public class DocumentFormattingHandler(BufferManager bufferManager, IEditorConfigOptionsProvider options)
    : DocumentFormattingHandlerBase
{
    public override Task<TextEditContainer?> Handle(DocumentFormattingParams request, CancellationToken cancellationToken)
    {
        if (bufferManager.IsVirtual(request.TextDocument.Uri))
            return Task.FromResult<TextEditContainer?>(null);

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

    protected override DocumentFormattingRegistrationOptions CreateRegistrationOptions(DocumentFormattingCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentFormattingRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }

    // The formatter itself lives in Socordia.Formatting, so the compiler's scc format and the editor share one
    // implementation. These forward to it, and keep the names the tests use.

    public static string Format(string text, EditorFormattingOptions? formatting = null) =>
        Formatter.Format(text, formatting);

    public static string FormatFrom(string text, int startDepth, EditorFormattingOptions? formatting = null) =>
        Formatter.FormatFrom(text, startDepth, formatting);

    public static bool PreservesTokens(string before, string after, bool sortImports = false) =>
        Formatter.PreservesTokens(before, after, sortImports);
}

