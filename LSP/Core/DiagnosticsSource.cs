using System.Collections.Concurrent;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// The diagnostics of each document as they were last computed. The push path stores them when it publishes, and the pull
// path reads them, so the editor sees the same problems whichever way it asks.
public sealed class DiagnosticsSource
{
    private readonly ConcurrentDictionary<DocumentUri, List<Diagnostic>> _byDocument = new();

    public void Store(DocumentUri uri, List<Diagnostic> diagnostics) => _byDocument[uri] = diagnostics;

    public void Forget(DocumentUri uri) => _byDocument.TryRemove(uri, out _);

    public List<Diagnostic> DiagnosticsFor(DocumentUri uri) =>
        _byDocument.TryGetValue(uri, out var diagnostics) ? diagnostics : [];
}