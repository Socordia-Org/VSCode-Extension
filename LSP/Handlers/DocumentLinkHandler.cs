using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.Semantics.Modules;

namespace Socordia.LSP.Handlers;

// Makes the module of each import clickable. The link opens the document that explicitly declares that module, when a
// single one is present in the project.
public class DocumentLinkHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features) : IDocumentLinkHandler
{
    public Task<DocumentLinkContainer?> Handle(DocumentLinkParams request, CancellationToken cancellationToken)
    {
        if (!features.DocumentLinks)
            return Task.FromResult<DocumentLinkContainer?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null || !ModuleLinks.IsCurrent(bufferManager, buffer))
            return Task.FromResult<DocumentLinkContainer?>(null);

        var model = workspace.Semantics.ModelFor(buffer, cancellationToken: cancellationToken);
        var links = new List<DocumentLink>();

        foreach (var import in model.GetImports())
        {
            var target = model.ResolveImportTarget(import);
            if (target is null)
                continue;

            if (ModuleLinks.PathSpanOf(buffer, import) is not { } span)
                continue;

            links.Add(new DocumentLink
            {
                Range = workspace.RangeOf(buffer, span),
                Target = DocumentUri.FromFileSystemPath(target.Document.Name)
            });
        }

        return Task.FromResult<DocumentLinkContainer?>(new DocumentLinkContainer(links));
    }

    // The document each module links to. A module declared by one open document links to it. A module declared by
    // several has no single document to open, so it is left out rather than linked to an arbitrary one.
    public static Dictionary<string, string> TargetsOf(IEnumerable<CompilationUnit> units) =>
        ModuleResolution.UniqueModuleTargets(units);

    public Task<DocumentLink> Handle(DocumentLink request, CancellationToken cancellationToken) => Task.FromResult(request);

    public DocumentLinkRegistrationOptions GetRegistrationOptions(DocumentLinkCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentLinkRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            ResolveProvider = false
        };
    }
}