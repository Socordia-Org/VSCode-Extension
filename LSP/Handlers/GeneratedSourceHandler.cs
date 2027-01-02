using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// The text of the generated-code preview document: the source the mixins of a document generated for one type. The
// client asks for it when the generated-code code lens opened the read-only document.
[Method(Name, Direction.ClientToServer)]
public record GeneratedSourceParams(string Uri) : IRequest<GeneratedSourceResult>
{
    public const string Name = "socordia/generatedSource";
}

public record GeneratedSourceResult(string? Text);

public class GeneratedSourceHandler(BufferManager bufferManager, Workspace workspace)
    : IJsonRpcRequestHandler<GeneratedSourceParams, GeneratedSourceResult>
{
    public Task<GeneratedSourceResult> Handle(GeneratedSourceParams request, CancellationToken cancellationToken)
    {
        if (ExpandedTypeRenderer.TryParse(request.Uri, out var expandedTarget, out var expandedDocument, out var offset))
            return Task.FromResult(new GeneratedSourceResult(
                ExpandedTypeRenderer.Render(bufferManager, workspace, expandedTarget, expandedDocument, offset, cancellationToken)));

        if (!GeneratedSourceRenderer.TryParse(request.Uri, out var target, out var document))
            return Task.FromResult(new GeneratedSourceResult(null));

        var text = GeneratedSourceRenderer.Render(bufferManager, workspace, target, document);
        return Task.FromResult(new GeneratedSourceResult(text));
    }
}
