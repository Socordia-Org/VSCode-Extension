using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Shows the values of the variables of the visible range while the debugger runs. The value is not known to the language
// server, so each variable is shown by its name, which is what the editor displays next to the declaration.
public class InlineValueHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features)
    : InlineValuesHandlerBase
{
    public override Task<Container<InlineValueBase>?> Handle(InlineValueParams request, CancellationToken cancellationToken)
    {
        if (!features.InlineValues)
            return Task.FromResult<Container<InlineValueBase>?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<Container<InlineValueBase>?>(null);

        var document = buffer.Document.Name;
        var values = new List<InlineValueBase>();

        foreach (var declaration in Walk(buffer.Declarations).OfType<VariableStatement>())
        {
            if (declaration.Span is not { } span)
                continue;

            var range = workspace.RangeOf(document, span);
            if (range.End.Line < request.Range.Start.Line || range.Start.Line > request.Range.End.Line)
                continue;

            var name = Workspace.NameOf(declaration) ?? string.Empty;
            values.Add(new InlineValueVariableLookup
            {
                Range = range,
                VariableName = name,
                CaseSensitiveLookup = true
            });
        }

        return Task.FromResult<Container<InlineValueBase>?>(new Container<InlineValueBase>(values));
    }

    private static IEnumerable<AstNode> Walk(AstNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var nested in Walk(child))
                yield return nested;
        }
    }

    protected override InlineValueRegistrationOptions CreateRegistrationOptions(InlineValueClientCapabilities capability,
        ClientCapabilities clientCapabilities)
    {
        return new InlineValueRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}