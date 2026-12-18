using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// The text of a virtual document: the declarations of a type from a referenced assembly. The client asks for it when
// goto definition opened the document, because the editor cannot read it from disk.
[Method(Name, Direction.ClientToServer)]
public record MetadataSourceParams(string Uri) : IRequest<MetadataSourceResult>
{
    public const string Name = "socordia/metadataSource";
}

public record MetadataSourceResult(string? Text);

public class MetadataSourceHandler(Workspace workspace) : IJsonRpcRequestHandler<MetadataSourceParams, MetadataSourceResult>
{
    public Task<MetadataSourceResult> Handle(MetadataSourceParams request, CancellationToken cancellationToken)
    {
        if (!MetadataDeclarationRenderer.TryParse(request.Uri, out var fullName, out var document))
            return Task.FromResult(new MetadataSourceResult(null));

        var assemblies = workspace.MetadataAssembliesFor(document).ToList();
        var text = MetadataDeclarationRenderer.Render(assemblies, fullName);

        return Task.FromResult(new MetadataSourceResult(text));
    }
}
