using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.Formatting;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Formats the document right before the editor saves it, so the saved file is the formatted one. Only offered when the
// format-on-save feature is switched on in the editor settings.
public class FormatOnSaveHandler(BufferManager bufferManager, IEditorConfigOptionsProvider options, FeatureSettings features)
    : WillSaveWaitUntilTextDocumentHandlerBase
{
    public override Task<TextEditContainer?> Handle(WillSaveWaitUntilTextDocumentParams request, CancellationToken cancellationToken)
    {
        if (!features.FormatOnSave)
            return Task.FromResult<TextEditContainer?>(null);

        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<TextEditContainer?>(null);

        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<TextEditContainer?>(null);

        var text = buffer.Document.Text.ToString();
        var formatted = DocumentFormattingHandler.Format(text,
            EditorFormattingOptions.From(options.GetOptions(uri.GetFileSystemPath())));
        if (formatted == text)
            return Task.FromResult<TextEditContainer?>(new TextEditContainer());

        var lines = text.Split('\n');
        var edit = new TextEdit
        {
            Range = new Range(0, 0, lines.Length - 1, lines[^1].Length),
            NewText = formatted
        };

        return Task.FromResult<TextEditContainer?>(new TextEditContainer(edit));
    }

    protected override TextDocumentWillSaveWaitUntilRegistrationOptions CreateRegistrationOptions(
        TextSynchronizationCapability capability, ClientCapabilities clientCapabilities)
    {
        return new TextDocumentWillSaveWaitUntilRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}