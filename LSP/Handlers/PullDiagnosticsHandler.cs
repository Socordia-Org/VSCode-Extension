using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Answers the editor's own request for the diagnostics of a document. The diagnostics are the ones the push path publishes,
// so both paths show the same problems.
public class PullDiagnosticsHandler(DiagnosticsSource source, FeatureSettings features) : DocumentDiagnosticHandlerBase
{
    public override Task<RelatedDocumentDiagnosticReport> Handle(DocumentDiagnosticParams request, CancellationToken cancellationToken)
    {
        var items = features.PullDiagnostics
            ? source.DiagnosticsFor(request.TextDocument.Uri)
            : [];

        return Task.FromResult<RelatedDocumentDiagnosticReport>(new RelatedFullDocumentDiagnosticReport
        {
            Items = new Container<Diagnostic>(items)
        });
    }

    protected override DiagnosticsRegistrationOptions CreateRegistrationOptions(DiagnosticClientCapabilities capability,
        ClientCapabilities clientCapabilities)
    {
        return new DiagnosticsRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            InterFileDependencies = false,
            WorkspaceDiagnostics = false
        };
    }
}