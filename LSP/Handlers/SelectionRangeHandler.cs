using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Grows the selection from the word under the cursor to every block around it, up to the whole document. Each step
// is the next larger block that contains the previous one, so the editor expands in the order the code is nested.
public class SelectionRangeHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features) : SelectionRangeHandlerBase
{
    public override Task<Container<SelectionRange>?> Handle(SelectionRangeParams request, CancellationToken cancellationToken)
    {
        if (!features.SelectionRange)
            return Task.FromResult<Container<SelectionRange>?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<Container<SelectionRange>?>(null);

        var document = buffer.Document.Name;
        var text = buffer.Document.Text.ToString();
        var whole = WholeDocument(text);

        var ranges = request.Positions
            .Select(position => Build(buffer, document, workspace, uri, position, whole))
            .ToList();

        return Task.FromResult<Container<SelectionRange>?>(new Container<SelectionRange>(ranges));
    }

    // The chain of selections for one position, from the innermost block to the whole document. A step that repeats the
    // range of the step before it is skipped.
    private static SelectionRange Build(Socordia.CodeAnalysis.AST.CompilationUnit buffer, string document,
        Workspace workspace, DocumentUri uri, Position position, Range whole)
    {
        var offset = workspace.OffsetAt(uri, position);

        var spans = new List<(int Start, int End)>();
        CollectContaining(buffer.Declarations, offset, spans);

        // Outermost first, so the chain is built from the document down to the innermost block.
        var ranges = spans.Select(span => workspace.RangeOf(document, span)).ToList();
        ranges.Insert(0, whole);

        SelectionRange? chain = null;
        foreach (var range in ranges)
        {
            if (chain is not null && chain.Range == range)
                continue;

            chain = new SelectionRange { Range = range, Parent = chain };
        }

        return chain ?? new SelectionRange { Range = whole };
    }

    // Every block that contains the offset, innermost first, so the parent chain grows outward.
    private static void CollectContaining(AstNode node, int offset, List<(int Start, int End)> spans)
    {
        if (node is Block && node.Span is { } span && span.Start <= offset && offset <= span.End)
            spans.Add(span);

        foreach (var child in node.Children)
        {
            if (child.Span is { } childSpan && childSpan.Start <= offset && offset <= childSpan.End)
                CollectContaining(child, offset, spans);
        }
    }

    // The range that covers the whole text, from its first character to its last.
    private static Range WholeDocument(string text)
    {
        var line = 0;
        var character = 0;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                line++;
                character = 0;
            }
            else
            {
                character++;
            }
        }

        return new Range(0, 0, line, character);
    }

    protected override SelectionRangeRegistrationOptions CreateRegistrationOptions(SelectionRangeCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new SelectionRangeRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}