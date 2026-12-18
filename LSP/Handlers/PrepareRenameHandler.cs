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

        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<RangeOrPlaceholderRange?>(null);

        // Only a name that actually exists can be renamed, so the editor shows the right range and placeholder.
        if (workspace.GetIdentifierSpanAt(uri, request.Position) is not { } span)
            return Task.FromResult<RangeOrPlaceholderRange?>(null);

        return Task.FromResult<RangeOrPlaceholderRange?>(new RangeOrPlaceholderRange(new PlaceholderRange
        {
            Placeholder = identifier,
            Range = workspace.RangeOf(buffer, span)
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
