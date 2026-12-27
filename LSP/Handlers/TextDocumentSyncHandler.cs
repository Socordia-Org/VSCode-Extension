using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Macros;
using Socordia.CodeAnalysis.Parsing;
using Socordia.CodeAnalysis.Mixins;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

public class TextDocumentSyncHandler(
    BufferManager bufferManager,
    ILanguageServerFacade protocolProxy,
    Workspace workspace,
    AnalysisRunner analysis,
    DiagnosticsSource diagnosticsSource,
    FeatureSettings features)
    : ITextDocumentSyncHandler
{
    public static readonly TextDocumentSelector DocumentSelector = new(
        new TextDocumentFilter
        {
            Pattern = "**/*.scs"
        }
    );

    public TextDocumentSyncKind Change { get; } = TextDocumentSyncKind.Full;


    public TextDocumentAttributes GetTextDocumentAttributes(DocumentUri uri)
    {
        return new TextDocumentAttributes(uri, "back");
    }

    public Task<Unit> Handle(DidChangeTextDocumentParams request, CancellationToken cancellationToken)
    {
        var path = request.TextDocument.Uri.GetFileSystemPath();
        var text = request.ContentChanges.FirstOrDefault()?.Text ?? string.Empty;

        bufferManager.SetText(request.TextDocument.Uri, text);
        ParseAndPublish(request.TextDocument.Uri, path, text);

        return Unit.Task;
    }

    public Task<Unit> Handle(DidOpenTextDocumentParams request, CancellationToken cancellationToken)
    {
        // A declaration of a referenced type is a read-only virtual document. It belongs to no folder, so it is parsed
        // on its own: reading the folder of its fake path would scan the root of the drive.
        if (MetadataDeclarationRenderer.TryParse(request.TextDocument.Uri.ToString(), out var fullName, out var document))
        {
            OpenVirtual(request.TextDocument.Uri, fullName, document);
            return Unit.Task;
        }

        if (MixinSourceRenderer.TryParse(request.TextDocument.Uri.ToString(), out var mixinName, out var mixinDocument))
        {
            OpenMixinVirtual(request.TextDocument.Uri, mixinName, mixinDocument);
            return Unit.Task;
        }

        if (GeneratedSourceRenderer.TryParse(request.TextDocument.Uri.ToString(), out var target, out var generatedDocument))
        {
            OpenGeneratedVirtual(request.TextDocument.Uri, target, generatedDocument);
            return Unit.Task;
        }

        var path = request.TextDocument.Uri.GetFileSystemPath();

        // The editor's text wins over the file: an opened document can hold unsaved changes, for example after a
        // restart or when another tool changed the file in the meantime.
        var text = request.TextDocument.Text;

        bufferManager.SetText(request.TextDocument.Uri, text);

        // The project's other documents are read first, so a macro declared in one of them resolves here too.
        workspace.OpenFolder(path);

        ParseAndPublish(request.TextDocument.Uri, path, text);

        return Unit.Task;
    }

    // Parses the declarations of a referenced type into a buffer marked virtual. Goto definition reads it from there;
    // searches over the open documents skip it, and nothing is published for it.
    private void OpenVirtual(DocumentUri uri, string fullName, string document)
    {
        var assemblies = workspace.MetadataAssembliesFor(document).ToList();
        var text = MetadataDeclarationRenderer.Render(assemblies, fullName);
        if (text is null)
            return;

        bufferManager.MarkVirtual(uri);
        bufferManager.SetText(uri, text);
        bufferManager.AddOrUpdateBuffer(uri, new DocumentParser(bufferManager, _ => []).Parse(uri.GetFileSystemPath(), text));
    }

    // Parses the source of a referenced library's mixin into a buffer marked virtual, so goto definition can jump into
    // the mixin and searches skip it.
    private void OpenMixinVirtual(DocumentUri uri, string name, string document)
    {
        var text = MixinSourceRenderer.Render(workspace.AssembliesFor(document), name);
        if (text is null)
            return;

        bufferManager.MarkVirtual(uri);
        bufferManager.SetText(uri, text);
        bufferManager.AddOrUpdateBuffer(uri, new DocumentParser(bufferManager, _ => []).Parse(uri.GetFileSystemPath(), text));
    }

    // Parses the generated-code preview into a buffer marked virtual, so the editor can show it read-only without
    // searches or diagnostics treating its text as a source file of the project.
    private void OpenGeneratedVirtual(DocumentUri uri, string target, string document)
    {
        var text = GeneratedSourceRenderer.Render(bufferManager, workspace, target, document);
        if (text is null)
            return;

        bufferManager.MarkVirtual(uri);
        bufferManager.SetText(uri, text);

        try
        {
            bufferManager.AddOrUpdateBuffer(uri, new DocumentParser(bufferManager, _ => []).Parse(uri.GetFileSystemPath(), text));
        }
        catch (Exception)
        {
            // The preview is readable even when its text is not valid as a complete source file.
        }
    }

    // Parses the editor's text and publishes its diagnostics. Input the parser cannot handle yet keeps its text for
    // completion, so typing an incomplete line such as `import ` does not make the document disappear.
    private void ParseAndPublish(DocumentUri uri, string path, string text)
    {
        CompilationUnit cu;

        try
        {
            cu = ParseDocument(path, text);
        }
        catch (Exception)
        {
            // Keep the last tree that parsed, so symbols still resolve while the text is temporarily unparsable. The
            // text-only contexts in completion read the current text and do not need a matching tree.
            return;
        }

        bufferManager.AddOrUpdateBuffer(uri, cu);

        try
        {
            PublishDiagnostics(uri, cu);
        }
        catch (Exception exception)
        {
            // A failing analyzer must not make the parsed document disappear, but the reason is logged so a broken
            // rule can be found instead of silently showing no diagnostics at all.
            Console.Error.WriteLine($"Publishing the diagnostics of '{path}' failed: {exception}");
        }
    }

    // Sends the parser and macro messages of a document to the editor as diagnostics.
    private void PublishDiagnostics(DocumentUri uri, CompilationUnit cu)
    {
        // A parse collects the macros of the project's other documents as well, so a message can carry the position of
        // another file. Its range would then be drawn at those coordinates here, in a document that does not hold the
        // problem: a macro declared twice would be reported in every open file.
        var diagnostics = DiagnosticsFilter.OfDocument(cu).Select(msg => new Diagnostic
            {
                Message = msg.Text,
                Source = "Socordia",
                Range = ToRange(msg),
                Severity = msg.Severity == MessageSeverity.Warning
                    ? DiagnosticSeverity.Warning
                    : DiagnosticSeverity.Error
            }).ToList();

        // Analyzer findings carry their rule id in Code, which is how the editor links them to their quick fixes.
        // Silent and none findings are left out of the problems: their fixes are still offered by the code action handler.
        var projectAssemblies = workspace.AssembliesFor(cu.Document.Name).ToList();
        var projectAnalyzers = workspace.AnalyzersFor(cu.Document.Name).ToList();
        var units = bufferManager.GetBuffers().ToList();
        var contracts = new WorkspaceTypeContracts(units, projectAssemblies);
        foreach (var resolved in analysis.Run(cu, uri.GetFileSystemPath(), typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies),
                     projectAnalyzers, module => FunctionCatalog.NamesInModule(units, projectAssemblies, module), units, contracts,
                     workspace.Semantics, workspace.LanguageVersionFor(cu.Document.Name)))
        {
            if (SeverityMap.Of(resolved.Severity) is not { } severity)
                continue;

            diagnostics.Add(new Diagnostic
            {
                Code = resolved.Finding.Descriptor.Id,
                Message = resolved.Finding.Message,
                Source = "Socordia",
                Range = workspace.RangeOf(cu, resolved.Finding.Span),
                Severity = severity,
                Tags = DiagnosticTags.For(resolved.Finding.Descriptor.Id)
            });
        }

        diagnosticsSource.Store(uri, diagnostics);

        // Pull diagnostics are served from the store above; pushing them as well would duplicate every problem in
        // editors that show push and pull diagnostics in separate collections.
        if (features.PullDiagnostics)
            return;

        protocolProxy.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Diagnostics = diagnostics,
            Uri = uri
        });
    }

    // Publishes the diagnostics of every open document again, so a changed .editorconfig takes effect at once.
    public void RepublishOpenDocuments()
    {
        foreach (var uri in bufferManager.OpenUris().ToList())
        {
            var text = bufferManager.GetText(uri);
            if (text is null)
                continue;

            ParseAndPublish(uri, uri.GetFileSystemPath(), text);
        }

        // SendDiagnosticRefresh is generated as a notification, but the client only answers server-to-client refresh requests.
        if (features.PullDiagnostics && features.SupportsDiagnosticRefresh)
            _ = protocolProxy.Workspace.SendRequest(new DiagnosticRefreshParams(), CancellationToken.None);
    }

    public Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        bufferManager.Remove(request.TextDocument.Uri.GetFileSystemPath());
        diagnosticsSource.Forget(request.TextDocument.Uri);

        return Unit.Task;
    }

    public Task<Unit> Handle(DidSaveTextDocumentParams request, CancellationToken cancellationToken)
    {
        return Unit.Task;
    }

    // Parses the text and expands macros and mixins, so the buffer holds the same tree the compiler works on.
    private CompilationUnit ParseDocument(string documentPath, string text) =>
        new DocumentParser(bufferManager, workspace.MacroSourcesFor).Parse(documentPath, text);

    // Maps a message's position to an LSP range. Messages without a position point at the start of the document.
    private static Range ToRange(Message msg)
    {
        if (msg.Range is null)
        {
            return new Range(0, 0, 0, 0);
        }

        // The range covers the whole text the message is about: the end is found by walking the document from the start
        // for the length of the position, the same way the JSON diagnostics compute their end.
        var start = msg.Range.StartLineNumber - 1;
        var startColumn = msg.Range.StartColumnNumber - 1;
        var text = msg.Range.File.Text;
        var end = Math.Clamp(msg.Range.StartIndex + msg.Range.Length, 0, text.Length);
        var endLine = start;
        var endColumn = startColumn;

        for (var index = msg.Range.StartIndex; index < end; index++)
        {
            var character = text[index];
            if (character == '\r')
            {
                if (index + 1 < end && text[index + 1] == '\n')
                    index++;

                endLine++;
                endColumn = 0;
            }
            else if (character == '\n')
            {
                endLine++;
                endColumn = 0;
            }
            else
            {
                endColumn++;
            }
        }

        return new Range(start, startColumn, endLine, endColumn);
    }

    TextDocumentChangeRegistrationOptions IRegistration<TextDocumentChangeRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(TextSynchronizationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TextDocumentChangeRegistrationOptions
        {
            DocumentSelector = DocumentSelector,
            SyncKind = Change
        };
    }

    TextDocumentOpenRegistrationOptions IRegistration<TextDocumentOpenRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(TextSynchronizationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TextDocumentOpenRegistrationOptions
        {
            DocumentSelector = DocumentSelector
        };
    }

    TextDocumentCloseRegistrationOptions IRegistration<TextDocumentCloseRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(TextSynchronizationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TextDocumentCloseRegistrationOptions
        {
            DocumentSelector = DocumentSelector
        };
    }

    TextDocumentSaveRegistrationOptions IRegistration<TextDocumentSaveRegistrationOptions, TextSynchronizationCapability>.GetRegistrationOptions(TextSynchronizationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TextDocumentSaveRegistrationOptions
        {
            DocumentSelector = DocumentSelector
        };
    }
}
