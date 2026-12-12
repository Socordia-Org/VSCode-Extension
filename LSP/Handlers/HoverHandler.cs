using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class HoverHandler(BufferManager bufferManager, Workspace workspace, ILanguageServerFacade protocolProxy)
    : IHoverHandler
{
    private readonly ILanguageServerFacade protocolProxy = protocolProxy;

    public HoverRegistrationOptions GetRegistrationOptions(HoverCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new HoverRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            WorkDoneProgress = false
        };
    }

    public Task<Hover?> Handle(HoverParams request, CancellationToken token)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null) return Task.FromResult<Hover?>(null);

        var matchingNode = Innermost(buffer.Declarations, workspace.OffsetAt(uri, request.Position));

        if (matchingNode is null) return Task.FromResult<Hover?>(null);

        return Task.FromResult<Hover?>(new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Value = matchingNode.GetType().Name + ": " + matchingNode,
                Kind = MarkupKind.PlainText
            })
        });
    }

    // Returns the deepest node whose span contains the offset.
    private static AstNode? Innermost(AstNode node, int offset)
    {
        foreach (var child in node.Children)
        {
            var inner = Innermost(child, offset);
            if (inner is not null) return inner;
        }

        return node.Span is { } span && offset >= span.Start && offset <= span.End ? node : null;
    }
}
