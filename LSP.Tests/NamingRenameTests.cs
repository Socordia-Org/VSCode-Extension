using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Configuration;
using Socordia.LSP.Handlers;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;
using Xunit;

namespace Socordia.LSP.Tests;

public class NamingRenameTests
{
    private const string DeclaringPath = @"C:\project\shapes.scs";
    private const string UsingPath = @"C:\project\use.scs";

    private static (BufferManager Buffers, Workspace Workspace) Open(string declaring, string use)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(DeclaringPath), parser.Parse(DeclaringPath, declaring));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(UsingPath), parser.Parse(UsingPath, use));

        return (buffers, new Workspace(buffers));
    }

    [Fact]
    public void UsesInAnotherDocument_AreFoundByName()
    {
        var (_, workspace) = Open("class point { }\n", "func make() -> point { return 1; }\n");

        var documents = workspace.FindUsages("point").Select(usage => usage.Document).Distinct().ToList();

        // The declaration is not a use of its own name; the use in the other document is.
        Assert.Equal([UsingPath], documents.Where(d => string.Equals(d, UsingPath, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    [Fact]
    public async Task NamingAction_LeavesSameNamedSymbolsAndLiteralsAlone()
    {
        var root = Directory.CreateTempSubdirectory("lsp_naming_");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, ".editorconfig"),
                "root = true\n[*.scs]\nsocordia_naming.class.casing = pascal\n");
            var path = Path.Combine(root.FullName, "a.scs");
            var other = Path.Combine(root.FullName, "b.scs");
            var uri = DocumentUri.FromFileSystemPath(path);
            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, _ => []);
            buffers.AddOrUpdateBuffer(uri, parser.Parse(path,
                "module A;\nclass point {}\nfunc get() -> point { let text = \"point\"; return 1; }\n"));
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(other), parser.Parse(other,
                "module B;\nclass point {}\nfunc get() -> point { return 1; }\n"));
            var registry = new AnalyzerRegistry();
            var runner = new AnalysisRunner(registry, new DiagnosticSeverityResolver(new EditorConfigOptionsProvider(new EditorConfigReader())));
            var handler = new CodeActionHandler(buffers, new Workspace(buffers), runner, registry);

            var actions = await handler.Handle(new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Range = new Range(1, 0, 1, 14),
                Context = new CodeActionContext()
            }, CancellationToken.None);

            var rename = Assert.Single(actions!, action => action.CodeAction?.Title == "Rename to 'Point'");
            var changes = Assert.Single(rename.CodeAction!.Edit!.Changes!);
            Assert.Equal(uri, changes.Key);
            Assert.Equal(2, changes.Value.Count());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Fix_OffersTheCorrectedCasing()
    {
        var declaring = "class point { }\n";
        var (_, workspace) = Open(declaring, "func make() -> point { return 1; }\n");

        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(DeclaringPath, declaring);
        var context = new AnalysisContext(unit, _ => [], options: new Dictionary<string, string>
        {
            ["socordia_naming.class.casing"] = "pascal"
        });
        new NamingPrefixAnalyzer().Analyze(context);
        var finding = Assert.Single(context.Findings);
        var fix = Assert.Single(new NamingPrefixCodeFix().Fix(finding, declaring));

        Assert.Equal("Point", finding.Data);
        Assert.Equal("Rename to 'Point'", fix.Title);
    }
}
