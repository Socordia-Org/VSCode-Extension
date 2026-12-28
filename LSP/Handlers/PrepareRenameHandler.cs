using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class PrepareRenameHandler(BufferManager bufferManager, Workspace workspace) : PrepareRenameHandlerBase
{
    public override Task<RangeOrPlaceholderRange?> Handle(PrepareRenameParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<RangeOrPlaceholderRange?>(null);

        var finder = new SymbolReferences(workspace, cancellationToken, bufferManager);
        if (bufferManager.GetBuffer(uri) is not { } buffer || finder.At(buffer, request.Position) is not { } selected)
            return Task.FromResult<RangeOrPlaceholderRange?>(null);

        return Task.FromResult<RangeOrPlaceholderRange?>(new RangeOrPlaceholderRange(new PlaceholderRange
        {
            Placeholder = selected.Target.Name,
            Range = workspace.RangeOf(buffer, selected.Occurrence.Span)
        }));
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new RenameRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            PrepareProvider = true
        };
    }
}
