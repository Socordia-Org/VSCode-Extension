using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class HoverHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver) : IHoverHandler
{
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
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<Hover?>(null);

        var offset = workspace.OffsetAt(uri, request.Position);
        var identifierSpan = workspace.GetIdentifierSpanAt(uri, request.Position);
        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);
        var symbol = resolver.Resolve(buffer, cursorNode, identifier);

        if (symbol is null)
        {
            // A free function of an imported module can live in a referenced library, which has no source
            // declaration in the editor, so its signature is read from the assembly metadata.
            var library = FunctionCatalog.FromAssemblies(
                    workspace.AssembliesFor(buffer.Document.Name), ModuleNames.NamespacesOf(buffer, workspace.AssembliesFor(buffer.Document.Name)), identifier)
                .ToList();

            return Task.FromResult(library.Count == 0
                ? null
                : CreateHover(FunctionCatalog.Markup(library), buffer, identifierSpan));
        }

        var value = resolver.Describe(symbol);

        if (SymbolFormat.IsFreeFunction(symbol.Node))
        {
            // A call of an overloaded free function shows every overload; the declaration itself shows its own
            // signature. The declaration is recognized by the cursor being on the name in its signature.
            var onDeclaration = ReferenceEquals(symbol.Unit, buffer)
                                && workspace.SpanOfName(buffer, symbol.Node, identifier) is { } declarationSpan
                                && identifierSpan is { } cursor
                                && declarationSpan.Start <= cursor.Start
                                && declarationSpan.End >= cursor.End;

            if (!onDeclaration)
            {
                var overloads = FunctionCatalog.FromOpenUnits(buffer, bufferManager.GetBuffers(), identifier).ToList();
                if (overloads.Count > 1)
                {
                    value = FunctionCatalog.Markup(overloads);
                    if (resolver.DocumentationOf(symbol) is { Length: > 0 } doc)
                        value += $"\n\n{doc}";
                }
            }
        }

        return Task.FromResult<Hover?>(CreateHover(value, buffer, identifierSpan));
    }

    private Hover CreateHover(string value, CompilationUnit buffer, (int Start, int End)? span)
    {
        var hover = new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Value = value,
                Kind = MarkupKind.Markdown
            })
        };

        if (span is { } range)
            hover = hover with { Range = workspace.RangeOf(buffer, range) };

        return hover;
    }
}