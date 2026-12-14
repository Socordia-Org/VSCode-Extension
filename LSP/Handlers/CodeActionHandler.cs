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
                foreach (var fix in provider.Fix(finding, text))
                {
                    actions.Add(new CommandOrCodeAction(new CodeAction
                    {
                        Title = fix.Title,
                        Kind = CodeActionKind.QuickFix,
                        Diagnostics = new Container<Diagnostic>(ToDiagnostic(buffer, resolved)),
                        Edit = new WorkspaceEdit
                        {
                            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
                            {
                                [uri] = fix.Changes.Select(change => new TextEdit
                                {
                                    NewText = change.NewText,
                                    Range = workspace.RangeOf(buffer, (change.Start, change.End))
                                })
                            }
                        }
                    }));
                }
            }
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

    // Findings are computed on demand, so a fix always matches the document the editor shows. A finding set to none has
    // no fixes; a silent one keeps its fixes even though it is not in the problems.
    private IEnumerable<ResolvedFinding> FindingsIn(Socordia.CodeAnalysis.AST.CompilationUnit buffer, string filePath,
        Range requested)
    {
        var projectAssemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();
        return runner.Run(buffer, filePath, typeName => Utils.NamespacesDeclaring(typeName, projectAssemblies), projectAssemblies,
                module => FunctionCatalog.NamesInModule(bufferManager.GetBuffers(), projectAssemblies, module))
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
            Severity = SeverityMap.Of(resolved.Severity) ?? DiagnosticSeverity.Hint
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
}
