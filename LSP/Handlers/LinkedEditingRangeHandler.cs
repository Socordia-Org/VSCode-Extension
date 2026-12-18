using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Links the name of an XML doc comment tag with its closing tag, so that renaming one also renames the other. The
// tags are read from the `///` lines of the document text, because the doc comment is not part of the syntax tree.
public class LinkedEditingRangeHandler(BufferManager bufferManager, Workspace workspace) : LinkedEditingRangeHandlerBase
{
    public override Task<LinkedEditingRanges?> Handle(LinkedEditingRangeParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<LinkedEditingRanges?>(null);

        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<LinkedEditingRanges?>(null);

        var text = buffer.Document.Text.ToString();
        var offset = workspace.OffsetAt(uri, request.Position);

        var pair = DocTagPairs.Find(text, offset);
        if (pair is null)
            return Task.FromResult<LinkedEditingRanges?>(null);

        var (open, close) = pair.Value;
        var ranges = new List<Range>
        {
            workspace.RangeOf(buffer.Document.Name, open),
            workspace.RangeOf(buffer.Document.Name, close)
        };

        return Task.FromResult<LinkedEditingRanges?>(new LinkedEditingRanges
        {
            Ranges = new Container<Range>(ranges),
            WordPattern = "[A-Za-z_][A-Za-z0-9_.-]*"
        });
    }

    protected override LinkedEditingRangeRegistrationOptions CreateRegistrationOptions(LinkedEditingRangeClientCapabilities capability,
        ClientCapabilities clientCapabilities)
    {
        return new LinkedEditingRangeRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}

