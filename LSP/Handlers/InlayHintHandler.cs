using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Shows the type of a variable that is written without one: `let count = 3;` gets a hint `: i32` after its name,
// the way the C# extension shows `int` for a `var`. The type comes from the initializer, so where it cannot be
// inferred there is no hint instead of a wrong one.
public class InlayHintHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver,
    EditorSettings settings) : InlayHintsHandlerBase
{
    public override Task<InlayHintContainer?> Handle(InlayHintParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null || !settings.VariableTypeHints)
            return Task.FromResult<InlayHintContainer?>(new InlayHintContainer());

        _ = resolver;
        var model = workspace.Semantics.ModelFor(buffer, cancellationToken: cancellationToken);

        InlayHint[] hints =
        [
            .. buffer.Declarations.ThisAndDescendents
                .OfType<VariableStatement>()
                .Where(variable => variable.Type is null or NoTypeName)
                .Select(variable => new
                {
                    Variable = variable,
                    Type = model.GetTypeInfo(variable.Initializer).Display,
                    Span = workspace.SpanOfName(buffer, variable, variable.Name)
                })
                .Where(entry => entry.Type is not null && entry.Span is not null)
                .Select(entry => new InlayHint
                {
                    Position = workspace.RangeOf(buffer, entry.Span!.Value).End,
                    Label = ": " + entry.Type,
                    Kind = InlayHintKind.Type,
                    // The hint stands right after the name, so only a space before it is needed.
                    PaddingLeft = true
                })
        ];

        return Task.FromResult<InlayHintContainer?>(new InlayHintContainer(hints));
    }

    // The hint is complete when it is sent, so the editor never asks to resolve one. The method is part of the
    // base class all the same and hands the hint back unchanged.
    public override Task<InlayHint> Handle(InlayHint request, CancellationToken cancellationToken) =>
        Task.FromResult(request);

    protected override InlayHintRegistrationOptions CreateRegistrationOptions(InlayHintClientCapabilities capability,
        ClientCapabilities clientCapabilities)
    {
        return new InlayHintRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            // The type is known with the request, so the editor never has to resolve a hint.
            ResolveProvider = false
        };
    }
}
