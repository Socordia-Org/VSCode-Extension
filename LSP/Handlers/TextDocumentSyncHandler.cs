using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Window;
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

    private static readonly TimeSpan EditDelay = TimeSpan.FromMilliseconds(150);
    private readonly object _documentGate = new();
    private readonly Dictionary<DocumentUri, int?> _versions = new();
    private readonly HashSet<string> _checkedProjects = new(Workspace.Paths);


    public TextDocumentAttributes GetTextDocumentAttributes(DocumentUri uri)
    {
        return new TextDocumentAttributes(uri, "back");
    }

    public Task<Unit> Handle(DidChangeTextDocumentParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri) || request.ContentChanges.LastOrDefault() is not { } change)
            return Unit.Task;

        UpdateDocument(uri, request.TextDocument.Version, change.Text, EditDelay);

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

        if (ExpandedTypeRenderer.TryParse(request.TextDocument.Uri.ToString(), out _, out _, out _))
        {
            bufferManager.MarkVirtual(request.TextDocument.Uri);
            bufferManager.SetText(request.TextDocument.Uri, request.TextDocument.Text);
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

        var uri = request.TextDocument.Uri;
        lock (_documentGate)
        {
            diagnosticsSource.Forget(uri);
            bufferManager.SetText(uri, text);
            _versions[uri] = request.TextDocument.Version;

            // Load the project's other files before parsing so a macro declared there resolves here too.
            workspace.OpenFolder(path);
            WarnAboutNewerSdk(path);
            ParseAndSchedule(uri, path, text, request.TextDocument.Version, TimeSpan.Zero);
        }

        return Unit.Task;
    }

    private void WarnAboutNewerSdk(string path)
    {
        if (ProjectModel.FindSocordiaProjectFile(path) is not { } project || !_checkedProjects.Add(project))
            return;

        try
        {
            if (CompilerInfo.NewerSdkWarning(File.ReadAllText(project)) is { } warning)
                protocolProxy.Window.ShowMessage(new ShowMessageParams { Type = MessageType.Warning, Message = warning });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Socordia: '{project}' could not be read: {e.Message}");
        }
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

    // Parsing replaces the tree immediately. The more expensive analyzers run after a short quiet period; a newer
    // edit cancels the previous run before it can replace the editor's current diagnostics.
    private void UpdateDocument(DocumentUri uri, int? version, string text, TimeSpan delay)
    {
        var path = uri.GetFileSystemPath();
        lock (_documentGate)
        {
            if (!_versions.TryGetValue(uri, out var previous) || (version is not null && version <= previous))
                return;

            diagnosticsSource.Forget(uri);
            bufferManager.SetText(uri, text);
            _versions[uri] = version;
            ParseAndSchedule(uri, path, text, version, delay);
        }
    }

    private void ParseAndSchedule(DocumentUri uri, string path, string text, int? version, TimeSpan delay)
    {
        CompilationUnit cu;
        try
        {
            cu = ParseDocument(path, text);
            bufferManager.AddOrUpdateBuffer(uri, cu);
        }
        catch (Exception)
        {
            // Keep the previous tree for navigation, but do not publish diagnostics for that older text.
            ScheduleDiagnostics(uri, path, null, version, delay);
            return;
        }

        ScheduleDiagnostics(uri, path, cu, version, delay);
    }

    private void ScheduleDiagnostics(DocumentUri uri, string path, CompilationUnit? cu, int? version, TimeSpan delay) =>
        diagnosticsSource.Schedule(uri, delay,
            token => cu is null ? [] : CollectDiagnostics(path, cu, token),
            features.PullDiagnostics ? null : diagnostics => protocolProxy.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
            {
                Diagnostics = diagnostics,
                Uri = uri,
                Version = version
            }));

    private List<Diagnostic> CollectDiagnostics(string path, CompilationUnit cu, CancellationToken cancellationToken)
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
        var units = workspace.UnitsFor(cu.Document.Name);
        var contracts = new WorkspaceTypeContracts(units, projectAssemblies);
        foreach (var resolved in analysis.Run(cu, path, typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies),
                     projectAnalyzers, module => FunctionCatalog.NamesInModule(units, projectAssemblies, module), units, contracts,
                     workspace.Semantics.ForDocument(cu.Document.Name), workspace.LanguageVersionFor(cu.Document.Name),
                     () => Utils.KnownNamespaces(projectAssemblies), cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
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

        return diagnostics;
    }

    // Publishes the diagnostics of every open document again, so a changed .editorconfig takes effect at once.
    public void RepublishOpenDocuments()
    {
        lock (_documentGate)
        {
            foreach (var (uri, version) in _versions)
            {
                if (bufferManager.GetText(uri) is { } text)
                {
                    diagnosticsSource.Forget(uri);
                    ParseAndSchedule(uri, uri.GetFileSystemPath(), text, version, TimeSpan.Zero);
                }
            }
        }

        // SendDiagnosticRefresh is generated as a notification, but the client only answers server-to-client refresh requests.
        if (features.PullDiagnostics && features.SupportsDiagnosticRefresh)
            _ = protocolProxy.Workspace.SendRequest(new DiagnosticRefreshParams(), CancellationToken.None);
    }

    public Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        lock (_documentGate)
        {
            diagnosticsSource.Forget(uri);
            bufferManager.Remove(uri);
            if (_versions.Remove(uri))
            {
                workspace.ReloadSourceFromDisk(uri);
                if (!features.PullDiagnostics)
                    protocolProxy.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams { Uri = uri, Diagnostics = [] });
            }
        }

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
