using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Macros;
using Socordia.CodeAnalysis.Parsing;
using Socordia.CodeAnalysis.Mixins;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

internal class TextDocumentSyncHandler(
    BufferManager bufferManager,
    ILanguageServerFacade protocolProxy,
    Workspace workspace,
    AnalysisRunner analysis)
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
            // Keep the text for completion, but drop a stale tree that no longer matches it.
            bufferManager.RemoveBuffer(uri);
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
        var diagnostics = cu.Messages.Select(msg => new Diagnostic
        {
            Message = msg.Text,
            Source = "Socordia",
            Range = ToRange(msg),
            Severity = msg.Severity == MessageSeverity.Warning
                ? DiagnosticSeverity.Warning
                : DiagnosticSeverity.Error
        }).ToList();

        // Analyzer findings carry their rule id in Code, which is how the editor links them to their quick fixes.
        var projectAssemblies = workspace.AssembliesFor(cu.Document.Name).ToList();
        diagnostics.AddRange(analysis.Run(cu, typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies), projectAssemblies,
            module => FunctionCatalog.NamesInModule(bufferManager.GetBuffers(), projectAssemblies, module)).Select(finding => new Diagnostic
        {
            Code = finding.Descriptor.Id,
            Message = finding.Message,
            Source = "Socordia",
            Range = workspace.RangeOf(cu, finding.Span),
            Severity = finding.Descriptor.Severity == MessageSeverity.Warning
                ? DiagnosticSeverity.Warning
                : DiagnosticSeverity.Error
        }));

        protocolProxy.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
        {
            Diagnostics = diagnostics,
            Uri = uri
        });
    }

    public Task<Unit> Handle(DidCloseTextDocumentParams request, CancellationToken cancellationToken)
    {
        bufferManager.Remove(request.TextDocument.Uri.GetFileSystemPath());

        return Unit.Task;
    }

    public Task<Unit> Handle(DidSaveTextDocumentParams request, CancellationToken cancellationToken)
    {
        return Unit.Task;
    }

    // Parses the text and expands macros, so the buffer holds the same tree the compiler works on.
    private CompilationUnit ParseDocument(string documentPath, string text)
    {
        var cu = CompilationUnit.FromText(documentPath, text);
        var expander = new MacroExpander(cu.Messages, isDebug: true);

        // Macros are collected from every document of the project first, so a call can use a macro declared in
        // another file. The document being parsed is skipped, because its buffer may still hold the previous text.
        foreach (var unit in bufferManager.GetBuffers())
        {
            if (string.Equals(unit.Document.Name, documentPath, StringComparison.OrdinalIgnoreCase))
                continue;

            expander.Collect(unit.Declarations);
        }

        expander.Collect(cu.Declarations);

        // Mixins are read from every document first, then applied to this one, so a type can include a mixin of
        // another file. The declarations stay in the tree, so the editor can show where a member came from.
        var mixins = new MixinExpander(cu.Messages);
        foreach (var unit in bufferManager.GetBuffers())
        {
            mixins.Collect(unit);
        }

        mixins.Collect(cu);

        // Referenced libraries carry the source of their macros and mixins in an assembly attribute, the same way the
        // compiler reads them. Without this a mixin of a library is unknown here while the compiler applies it.
        var libraries = workspace.MacroSourcesFor(documentPath)
            .Select(CompilationUnit.FromText)
            .ToList();

        foreach (var library in libraries)
        {
            cu.Messages.AddRange(library.Messages);
            mixins.Collect(library);
        }

        mixins.Expand(cu, keepDeclarations: true);

        foreach (var library in libraries)
        {
            expander.Collect(library.Declarations, fromReference: true);
        }

        // Passing the document gives every message a position, so the editor shows it where the problem is.
        expander.Expand(cu.Declarations, cu.Document);

        return cu;
    }

    // Maps a message's position to an LSP range. Messages without a position point at the start of the document.
    private static Range ToRange(Message msg)
    {
        if (msg.Range is null)
        {
            return new Range(0, 0, 0, 0);
        }

        // The position only has a start, so the range covers the start of the text. The end is not known.
        var start = msg.Range.StartLineNumber - 1;
        var startColumn = msg.Range.StartColumnNumber - 1;

        return new Range(start, startColumn, start, startColumn + 1);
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
