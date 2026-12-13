using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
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

        var offset = workspace.OffsetAt(uri, request.Position);
        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);

        if (cursorNode is null) return Task.FromResult<Hover?>(null);


        var identifier = workspace.GetIdentifierAt(uri, request.Position);
        var definition = identifier is null
            ? null
            : ScopeResolver.Resolve(buffer.Declarations, cursorNode, identifier) as Declaration;

        var value = definition is null
            ? cursorNode.GetType().Name + ": " + cursorNode
            : Describe(definition);

        return Task.FromResult<Hover?>(new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Value = value,
                Kind = MarkupKind.PlainText
            })
        });
    }

    // Shows the signature of a function, and the doc comment of any declaration that has one.
    private static string Describe(Declaration declaration)
    {
        var header = declaration is FunctionDefinition function
            ? $"func {function.Signature.Name.Name}({string.Join(", ", function.Signature.Parameters.Select(p => $"{p.Name} : {p.Type}"))}){(function.Signature.ReturnType is { } returnType ? $": {returnType}" : string.Empty)}"
            : declaration.GetType().Name + ": " + declaration;

        var docText = declaration.DocComment?.Document.DocumentElement?.InnerText.Trim();

        return string.IsNullOrEmpty(docText) ? header : $"{header}\n\n{docText}";
    }
}