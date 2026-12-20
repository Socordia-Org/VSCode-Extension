using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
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
        var actions = new List<CommandOrCodeAction>();

        foreach (var resolved in FindingsIn(buffer, uri.GetFileSystemPath(), request.Range))
        {
            var finding = resolved.Finding;

            foreach (var provider in registry.FixesFor(finding.Descriptor.Id))
            {
                foreach (var fix in ProjectWide(provider, finding, text, workspace, uri.GetFileSystemPath()))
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

        // Each finding can be switched to another severity in the nearest .editorconfig. The current level is not offered.
        foreach (var resolved in FindingsIn(buffer, uri.GetFileSystemPath(), request.Range))
        {
            actions.AddRange(SeverityActions(uri, buffer, resolved));
        }

        // Refactorings do not depend on a finding, so they are offered for every request on the document.
        foreach (var refactoring in registry.Refactorings)
        {
            if (refactoring.Refactor(buffer, text) is not { } change)
                continue;

            actions.Add(new CommandOrCodeAction(new CodeAction
            {
                Title = refactoring.Title,
                Kind = CodeActionKind.Refactor,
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

// One quick fix per other severity level. The edit sets the rule in the nearest .editorconfig, or creates one next to
    // the document when there is none.
    private IEnumerable<CommandOrCodeAction> SeverityActions(DocumentUri uri, Socordia.CodeAnalysis.AST.CompilationUnit buffer,
        ResolvedFinding resolved)
    {
        var rule = resolved.Finding.Descriptor.Id;
        var documentPath = uri.GetFileSystemPath();
        var config = EditorConfigWriter.NearestConfig(documentPath);

        foreach (var level in new[] { ConfiguredSeverity.None, ConfiguredSeverity.Warning, ConfiguredSeverity.Error })
        {
            if (level == resolved.Severity)
                continue;

            var severity = level.ToString().ToLowerInvariant();
            var title = $"Set {rule} to {severity} in .editorconfig";

            var edit = config is null
                ? CreateConfig(documentPath, rule, severity)
                : ChangeConfig(config, rule, severity);

            yield return new CommandOrCodeAction(new CodeAction
            {
                Title = title,
                Kind = CodeActionKind.QuickFix,
                Edit = edit
            });
        }
    }

    // Rewrites the nearest existing .editorconfig with the new severity.
    private static WorkspaceEdit ChangeConfig(string config, string rule, string severity)
    {
        var uri = DocumentUri.FromFileSystemPath(config);
        var text = File.ReadAllText(config);
        var updated = EditorConfigWriter.SetSeverity(text, rule, severity);
        var lines = text.Split('\n');
        var range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, lines.Length - 1, lines[^1].Length);

        return new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [uri] = [new TextEdit { Range = range, NewText = updated }]
            }
        };
    }

    // Creates an .editorconfig next to the document that holds only the severity of the rule.
    private static WorkspaceEdit CreateConfig(string documentPath, string rule, string severity)
    {
        var folder = Path.GetDirectoryName(documentPath) ?? string.Empty;
        var uri = DocumentUri.FromFileSystemPath(Path.Combine(folder, ".editorconfig"));

        return new WorkspaceEdit
        {
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                new WorkspaceEditDocumentChange(new CreateFile { Uri = uri, Options = new CreateFileOptions { Overwrite = false, IgnoreIfExists = true } }),
                new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = null },
                    Edits = new TextEditContainer(new TextEdit
                    {
                        Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 0, 0),
                        NewText = EditorConfigWriter.SetSeverity(string.Empty, rule, severity)
                    })
                }))
        };
    }

    // Findings are computed on demand, so a fix always matches the document the editor shows. A finding set to none has
    // no fixes; a silent one keeps its fixes even though it is not in the problems.
    private IEnumerable<ResolvedFinding> FindingsIn(Socordia.CodeAnalysis.AST.CompilationUnit buffer, string filePath,
        Range requested)
    {
        var projectAssemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();
        var projectAnalyzers = workspace.AnalyzersFor(buffer.Document.Name).ToList();
        var units = bufferManager.GetBuffers().ToList();
        var contracts = new WorkspaceTypeContracts(units, projectAssemblies);
        return runner.Run(buffer, filePath, typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies), projectAnalyzers,
                module => FunctionCatalog.NamesInModule(units, projectAssemblies, module), units, contracts)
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
            CodeActionKinds = new Container<CodeActionKind>(CodeActionKind.QuickFix, CodeActionKind.Refactor)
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

    // A rename changes every reference to the declaration. The current document keeps the edits the fix gives it; every
    // other document gets its references here, found by name as the rename request finds top-level declarations.
    private static IEnumerable<CodeFix> ProjectWide(ICodeFixProvider provider, Finding finding, string text,
        Workspace workspace, string currentDocument)
    {
        foreach (var fix in provider.Fix(finding, text))
        {
            yield return fix.Title.StartsWith("Rename to", StringComparison.Ordinal)
                ? WithReferences(fix, finding, workspace, currentDocument)
                : fix;
        }
    }

    private static CodeFix WithReferences(CodeFix rename, Finding finding, Workspace workspace, string currentDocument)
    {
        var oldName = finding.Message.Split('\'')[1];
        var others = new Dictionary<string, IReadOnlyList<TextChange>>(StringComparer.OrdinalIgnoreCase);

        // Every use of the name in an open document, outside comments and literals; the declarations are left to the rename itself.
        var declarations = workspace.FindReferencesTo(oldName).ToList();
        foreach (var (document, span) in workspace.FindUsages(oldName, declarations))
        {
            if (string.Equals(document, currentDocument, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!others.TryGetValue(document, out var list))
                others[document] = list = [];

            ((List<TextChange>)list).Add(new TextChange(span.Start, span.End, finding.Data!));
        }

        return others.Count == 0 ? rename : rename with { OtherDocuments = others };
    }
}
