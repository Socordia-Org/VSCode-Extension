using MediatR;
using OmniSharp.Extensions.JsonRpc;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

[Method(Name, Direction.ClientToServer)]
public record MixinExpansionTraceParams(string Uri) : IRequest<MixinExpansionTraceResult>
{
    public const string Name = "socordia/mixinExpansionTrace";
}

public record MixinExpansionTraceResult(string? Text);

public sealed class MixinExpansionTraceHandler(BufferManager buffers, Workspace workspace)
    : IJsonRpcRequestHandler<MixinExpansionTraceParams, MixinExpansionTraceResult>
{
    public Task<MixinExpansionTraceResult> Handle(MixinExpansionTraceParams request, CancellationToken cancellationToken)
    {
        if (!MixinExpansionTraceRenderer.TryParse(request.Uri, out var mixin, out var document, out var target, out var json))
            return Task.FromResult(new MixinExpansionTraceResult(null));
        return Task.FromResult(new MixinExpansionTraceResult(
            MixinExpansionTraceRenderer.Render(buffers, workspace, mixin, document, target, json)));
    }
}
