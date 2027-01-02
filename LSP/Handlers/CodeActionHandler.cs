using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Serves quick fixes for the findings of the analyzers. Each fix is a code action the editor shows on the diagnostic.
public class CodeActionHandler(BufferManager bufferManager, Workspace workspace, AnalysisRunner runner,
    AnalyzerRegistry registry) : CodeActionHandlerBase
{
    public override Task<CommandOrCodeActionContainer?> Handle(CodeActionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<CommandOrCodeActionContainer?>(null);

        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<CommandOrCodeActionContainer?>(null);

        var text = buffer.Document.Text;
        if (bufferManager.GetText(uri) is { } currentText && currentText != text)
            return Task.FromResult<CommandOrCodeActionContainer?>(null);

        var actions = new List<CommandOrCodeAction>();
        var only = request.Context.Only;
        bool Wants(CodeActionKind kind) => only is null || !only.Any() || only.Any(parent =>
            kind.ToString() == parent.ToString() || kind.ToString().StartsWith(parent + ".", StringComparison.Ordinal));

        var projectAnalyzers = workspace.AnalyzersFor(buffer.Document.Name).ToList();
        var findings = Wants(CodeActionKind.QuickFix)
            ? FindingsIn(buffer, uri.GetFileSystemPath(), request.Range, projectAnalyzers, cancellationToken).ToArray()
            : [];

        foreach (var resolved in findings)
        {
            var finding = resolved.Finding;

            foreach (var provider in registry.FixesFor(finding.Descriptor.Id, projectAnalyzers))
            {
                foreach (var fix in FixesFor(provider, finding, buffer, cancellationToken))
                {
                    actions.Add(new CommandOrCodeAction(new CodeAction
                    {
                        Title = fix.Title,
                        Kind = CodeActionKind.QuickFix,
                        Diagnostics = new Container<Diagnostic>(ToDiagnostic(buffer, resolved)),
                        Edit = FixWorkspaceEdit(uri, buffer, fix, uri.GetFileSystemPath())
                    }));
                }
            }
        }

        // Each rule can be switched to another severity in the nearest .editorconfig. One action per rule opens a quick
        // pick of the levels in the editor and then runs the server command that writes the file.
        var configuredRules = new HashSet<string>(StringComparer.Ordinal);
        foreach (var resolved in findings)
        {
            var rule = resolved.Finding.Descriptor.Id;
            if (!configuredRules.Add(rule))
                continue;

            var title = $"Set {rule} severity in .editorconfig...";
            actions.Add(new CommandOrCodeAction(new CodeAction
            {
                Title = title,
                Kind = CodeActionKind.QuickFix,
                Command = new Command
                {
                    Title = title,
                    Name = "socordia.configureSeverity",
                    Arguments = new JArray { uri.ToString(), rule, resolved.Severity.ToString().ToLowerInvariant() }
                }
            }));
        }

        // SOC046 is repaired by raising SocordiaLangVersion in the project file to the version the feature needs.
        foreach (var resolved in findings)
        {
            if (resolved.Finding.Descriptor.Id != LanguageVersionAnalyzer.Descriptor.Id || resolved.Finding.Data is not { } minimum)
                continue;

            var title = $"Set SocordiaLangVersion to {minimum}";
            actions.Add(new CommandOrCodeAction(new CodeAction
            {
                Title = title,
                Kind = CodeActionKind.QuickFix,
                Diagnostics = new Container<Diagnostic>(ToDiagnostic(buffer, resolved)),
                Command = new Command
                {
                    Title = title,
                    Name = ExecuteCommandHandler.SetLanguageVersion,
                    Arguments = new JArray { uri.ToString(), minimum }
                }
            }));
        }

        // Refactorings do not depend on a finding, so they are offered for every request on the document.
        foreach (var refactoring in Wants(CodeActionKind.Refactor) ? registry.RefactoringsFor(projectAnalyzers) : registry.Refactorings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var kind = refactoring is SortImportsRefactoring ? CodeActionKind.SourceOrganizeImports : CodeActionKind.Refactor;
            if (!Wants(kind) || refactoring.Refactor(buffer, text) is not { } change)
                continue;

            actions.Add(new CommandOrCodeAction(new CodeAction
            {
                Title = refactoring.Title,
                Kind = kind,
                Edit = new WorkspaceEdit
                {
                    Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                    {
                        [uri] = change.Changes.Select(c => new TextEdit
                        {
                            NewText = c.NewText,
                            Range = workspace.RangeOf(buffer, (c.Start, c.End))
                        })
                    }
                }
            }));
        }

        return Task.FromResult<CommandOrCodeActionContainer?>(new CommandOrCodeActionContainer(actions));
    }

    // Every action already carries its edit, so resolving one only returns it unchanged.
    public override Task<CodeAction> Handle(CodeAction request, CancellationToken cancellationToken)
    {
        return Task.FromResult(request);
    }

    // Findings are computed on demand, so a fix always matches the document the editor shows. A finding set to none has
    // no fixes; a silent one keeps its fixes even though it is not in the problems.
    private IEnumerable<ResolvedFinding> FindingsIn(Socordia.CodeAnalysis.AST.CompilationUnit buffer, string filePath,
        Range requested, IReadOnlyList<string> projectAnalyzers, CancellationToken cancellationToken)
    {
        var projectAssemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();
        var units = workspace.UnitsFor(buffer.Document.Name);
        var contracts = new WorkspaceTypeContracts(units, projectAssemblies);
        return runner.Run(buffer, filePath, typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies), projectAnalyzers,
                module => FunctionCatalog.NamesInModule(units, projectAssemblies, module), units, contracts,
                workspace.Semantics.ForDocument(buffer.Document.Name), workspace.LanguageVersionFor(buffer.Document.Name),
                () => Utils.KnownNamespaces(projectAssemblies), cancellationToken)
            .Where(resolved => resolved.Severity != ConfiguredSeverity.None)
            .Where(resolved => Overlaps(workspace.RangeOf(buffer, resolved.Finding.Span), requested));
    }

    // The diagnostic a fix belongs to. A silent finding is not in the problems, but the editor still needs the
    // diagnostic on the action, so it is sent as a hint.
    private Diagnostic ToDiagnostic(Socordia.CodeAnalysis.AST.CompilationUnit buffer, ResolvedFinding resolved)
    {
        return new Diagnostic
        {
            Code = resolved.Finding.Descriptor.Id,
            Message = resolved.Finding.Message,
            Source = "Socordia",
            Range = workspace.RangeOf(buffer, resolved.Finding.Span),
            Severity = SeverityMap.Of(resolved.Severity) ?? DiagnosticSeverity.Hint,
            Tags = DiagnosticTags.For(resolved.Finding.Descriptor.Id)
        };
    }

    // True when the finding's range touches the requested range, so a fix appears when the cursor is on the name.
    private static bool Overlaps(Range finding, Range requested)
    {
        return finding.Start.Line <= requested.End.Line && requested.Start.Line <= finding.End.Line;
    }

    protected override CodeActionRegistrationOptions CreateRegistrationOptions(CodeActionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CodeActionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            CodeActionKinds = new Container<CodeActionKind>(CodeActionKind.QuickFix, CodeActionKind.Refactor,
                CodeActionKind.SourceOrganizeImports)
        };
    }

    // A fix that creates a file cannot use WorkspaceEdit.Changes, because a changed document has to exist in the
    // editor. It sends DocumentChanges: edits to existing documents, then a CreateFile followed by the initial text.
    private WorkspaceEdit FixWorkspaceEdit(DocumentUri uri, Socordia.CodeAnalysis.AST.CompilationUnit buffer, CodeFix fix,
        string currentPath)
    {
        // A rename moves the current file to the new name in its folder. The editor applies the move as a file operation.
        if (fix.RenameTo is { Length: > 0 } newName)
        {
            var folder = Path.GetDirectoryName(currentPath) ?? string.Empty;
            var target = Path.Combine(folder, newName + Path.GetExtension(currentPath));
            return new WorkspaceEdit
            {
                DocumentChanges = new Container<WorkspaceEditDocumentChange>(new WorkspaceEditDocumentChange(new RenameFile
                {
                    OldUri = uri,
                    NewUri = DocumentUri.FromFileSystemPath(target),
                    Options = new RenameFileOptions { Overwrite = false, IgnoreIfExists = true }
                }))
            };
        }

        if (fix.NewFiles is not { Count: > 0 } newFiles)
            return new WorkspaceEdit { Changes = FixEdits(uri, buffer, fix) };

        List<WorkspaceEditDocumentChange> changes = [];

        if (fix.Changes.Count > 0)
        {
            changes.Add(new WorkspaceEditDocumentChange(new TextDocumentEdit
            {
                TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = null },
                Edits = new TextEditContainer(fix.Changes.Select(change => new TextEdit
                {
                    NewText = change.NewText,
                    Range = workspace.RangeOf(buffer, (change.Start, change.End))
                }))
            }));
        }

        if (fix.OtherDocuments is not null)
        {
            foreach (var (path, edits) in fix.OtherDocuments)
            {
                changes.Add(new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier
                    {
                        Uri = DocumentUri.FromFileSystemPath(path),
                        Version = null
                    },
                    Edits = new TextEditContainer(edits.Select(change => new TextEdit
                    {
                        NewText = change.NewText,
                        Range = workspace.RangeOf(path, (change.Start, change.End))
                    }))
                }));
            }
        }

        var directory = Path.GetDirectoryName(currentPath) ?? string.Empty;

        foreach (var file in newFiles)
        {
            var path = Path.IsPathRooted(file.Path) ? file.Path : Path.Combine(directory, file.Path);
            var fileUri = DocumentUri.FromFileSystemPath(path);

            changes.Add(new WorkspaceEditDocumentChange(new CreateFile
            {
                Uri = fileUri,
                Options = new CreateFileOptions { Overwrite = false, IgnoreIfExists = true }
            }));
            changes.Add(new WorkspaceEditDocumentChange(new TextDocumentEdit
            {
                TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = fileUri, Version = null },
                Edits = new TextEditContainer(new TextEdit
                {
                    Range = new Range(0, 0, 0, 0),
                    NewText = file.Content
                })
            }));
        }

        return new WorkspaceEdit { DocumentChanges = new Container<WorkspaceEditDocumentChange>(changes) };
    }

    // The edits of a fix per document: the current document through its own changes, and every other document a fix
    // names through its OtherDocuments, with ranges taken from that document's own text.
    private Dictionary<DocumentUri, IEnumerable<TextEdit>> FixEdits(DocumentUri uri, Socordia.CodeAnalysis.AST.CompilationUnit buffer,
        CodeFix fix)
    {
        var changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
        {
            [uri] = fix.Changes.Select(change => new TextEdit
            {
                NewText = change.NewText,
                Range = workspace.RangeOf(buffer, (change.Start, change.End))
            }).ToList()
        };

        if (fix.OtherDocuments is null)
            return changes;

        foreach (var (path, edits) in fix.OtherDocuments)
        {
            var documentUri = DocumentUri.FromFileSystemPath(path);
            changes[documentUri] = edits.Select(change => new TextEdit
            {
                NewText = change.NewText,
                Range = workspace.RangeOf(path, (change.Start, change.End))
            }).ToList();
        }

        return changes;
    }

    private IEnumerable<CodeFix> FixesFor(ICodeFixProvider provider, Finding finding, CompilationUnit buffer,
        CancellationToken cancellationToken)
    {
        if (provider is not NamingPrefixCodeFix)
            return provider.Fix(finding, buffer.Document.Text);

        var references = new SymbolReferences(workspace, cancellationToken, bufferManager);
        var start = workspace.RangeOf(buffer, finding.Span).Start;
        if (finding.Data is not { Length: > 0 } newName || references.At(buffer, start) is not { } selection)
            return [];

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var changes = references.Find(selection.Target, includeDeclaration: true)
            .GroupBy(occurrence => occurrence.Unit.Document.Name, comparer)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<TextChange>)group
                .Select(occurrence => new TextChange(occurrence.Span.Start, occurrence.Span.End, newName)).ToList(), comparer);
        changes.Remove(buffer.Document.Name, out var ownChanges);
        return [new CodeFix($"Rename to '{newName}'", ownChanges ?? [], OtherDocuments: changes)];
    }
}
