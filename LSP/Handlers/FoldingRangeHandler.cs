using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class FoldingRangeHandler(BufferManager bufferManager, Workspace workspace) : FoldingRangeHandlerBase
{
    public override Task<Container<FoldingRange>?> Handle(FoldingRangeRequestParam request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<Container<FoldingRange>?>(null);

        var ranges = new List<FoldingRange>();
        CollectBlocks(buffer.Declarations, buffer.Document.Name, workspace, ranges);

        return Task.FromResult<Container<FoldingRange>?>(new Container<FoldingRange>(ranges));
    }

    // Every block that spans more than one line can be folded. Single-line blocks are left as they are.
    private static void CollectBlocks(AstNode node, string document, Workspace workspace, List<FoldingRange> ranges)
    {
        if (node is Block && node.Span is { } span)
        {
            var range = workspace.RangeOf(document, span);
            if (range.End.Line > range.Start.Line)
            {
                ranges.Add(new FoldingRange
                {
                    StartLine = range.Start.Line,
                    EndLine = range.End.Line
                });
            }
        }

        foreach (var child in node.Children)
            CollectBlocks(child, document, workspace, ranges);
    }

    protected override FoldingRangeRegistrationOptions CreateRegistrationOptions(FoldingRangeCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new FoldingRangeRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}
