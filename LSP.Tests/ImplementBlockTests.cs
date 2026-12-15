using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Tests;

// SOC023: an implement block in the file that also defines its type is moved to `<dateiname>.implementation.scs`.
public class ImplementBlockTests
{
    private static IReadOnlyList<Finding> Run(IDiagnosticAnalyzer analyzer, string text,
        string path = @"C:\project\main.scs", params CompilationUnit[] others)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(path, text);
        var context = new AnalysisContext(unit, _ => [], units: [unit, .. others]);
        analyzer.Analyze(context);

        return context.Findings;
    }

    private static CompilationUnit Parse(string path, string text)
    {
        var buffers = new BufferManager();
        return new DocumentParser(buffers, _ => []).Parse(path, text);
    }

    private static string Apply(string text, CodeFix fix)
    {
        var updated = text;

        foreach (var change in fix.Changes.OrderByDescending(change => change.Start))
            updated = updated[..change.Start] + change.NewText + updated[change.End..];

        return updated;
    }

    [Fact]
    public void ImplementBlockInTheDefinitionFile_IsReported()
    {
        const string text = """
            class MathTests
            {
            }

            implement MathTests
            {
                func Adds() { }
            }
            """;

        var finding = Assert.Single(Run(new ImplementBlockAnalyzer(), text));

        Assert.Equal("SOC023", finding.Descriptor.Id);
        Assert.Equal("main.implementation.scs", finding.Data);
        Assert.Contains("MathTests", finding.Message);
        Assert.IsType<ImplementationDeclaration>(finding.Node);
    }

    [Fact]
    public void ImplementBlockForATypeInAnotherFile_IsNotReported()
    {
        const string implementation = """
            implement MathTests
            {
                func Adds() { }
            }
            """;

        var definitions = Parse(@"C:\project\types.scs", "class MathTests\n{\n}\n");
        var findings = Run(new ImplementBlockAnalyzer(), implementation, @"C:\project\main.scs", definitions);

        Assert.Empty(findings);
    }

    [Fact]
    public void ImplementBlockForAnExternalType_IsNotReported()
    {
        const string text = """
            implement System.Text.StringBuilder
            {
                func Added() { }
            }
            """;

        Assert.Empty(Run(new ImplementBlockAnalyzer(), text));
    }

    [Fact]
    public void QualifiedImplementTarget_IsMatchedByItsTypeName()
    {
        const string text = """
            module Shop;

            class Point
            {
            }

            implement Shop.Point
            {
                func Get() { }
            }
            """;

        var finding = Assert.Single(Run(new ImplementBlockAnalyzer(), text));

        Assert.Contains("Point", finding.Message);
    }

    [Fact]
    public void CodeFix_MovesTheBlockIntoItsOwnFileAndKeepsHeader()
    {
        const string text = """
            module Shop;

            import Microsoft.VisualStudio.TestTools.UnitTesting;

            class Point
            {
            }

            implement Shop.Point
            {
                @TestMethod
                func Adds()
                {
                }
            }
            """;

        var finding = Assert.Single(Run(new ImplementBlockAnalyzer(), text, @"C:\project\Point.scs"));
        var fix = Assert.Single(new ImplementBlockCodeFix().Fix(finding, text));

        Assert.Equal("Move implement block to Point.implementation.scs", fix.Title);

        var updated = Apply(text, fix);
        Assert.Contains("class Point", updated);
        Assert.DoesNotContain("implement Shop.Point", updated);

        var newFile = Assert.Single(fix.NewFiles!);
        Assert.Equal("Point.implementation.scs", newFile.Path);
        Assert.Contains("module Shop;", newFile.Content);
        Assert.Contains("import Microsoft.VisualStudio.TestTools.UnitTesting;", newFile.Content);
        Assert.Contains("implement Shop.Point", newFile.Content);
        Assert.Contains("func Adds()", newFile.Content);
    }

    [Fact]
    public void AnalyzerIsRegisteredWithItsFix()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Analyzers, analyzer => analyzer is ImplementBlockAnalyzer);
        Assert.Contains(registry.FixesFor("SOC023"), fix => fix is ImplementBlockCodeFix);
    }

    // The editor gets the move as DocumentChanges: the block leaves the current document, the new file is created and
    // its initial text is written in the same workspace edit.
    [Fact]
    public async Task CodeAction_CreatesTheNewFileThroughDocumentChanges()
    {
        const string text = """
            import Microsoft.VisualStudio.TestTools.UnitTesting;

            class MathTests
            {
            }

            implement MathTests
            {
                func Adds() { }
            }
            """;

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"socordia_impl_{Guid.NewGuid():N}")).FullName;
        var path = Path.Combine(directory, "MathTests.scs");

        try
        {
            File.WriteAllText(path, text);
            File.WriteAllText(Path.Combine(directory, ".editorconfig"),
                "root = true\n[*.scs]\nsocordia_diagnostic.SOC023.severity = warning\n");

            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, _ => []);
            var uri = DocumentUri.FromFileSystemPath(path);
            buffers.AddOrUpdateBuffer(uri, parser.Parse(path, text));

            var workspace = new Workspace(buffers);
            var registry = new AnalyzerRegistry();
            var severities = new DiagnosticSeverityResolver(
                new EditorConfigOptionsProvider(new EditorConfigReader()));
            var handler = new CodeActionHandler(buffers, workspace, new AnalysisRunner(registry, severities), registry);

            var line = text[..text.IndexOf("implement MathTests", StringComparison.Ordinal)].Count(c => c == '\n');
            var request = new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Range = new Range(line, 0, line, 0),
                Context = new CodeActionContext()
            };

            var actions = (await handler.Handle(request, CancellationToken.None))!.ToArray();
            var action = Assert.Single(actions,
                candidate => candidate.CodeAction?.Title == "Move implement block to MathTests.implementation.scs");
            var changes = action.CodeAction!.Edit!.DocumentChanges!.ToArray();

            var create = Assert.Single(changes, change => change.IsCreateFile);
            var newUri = create.CreateFile!.Uri;
            Assert.Equal(DocumentUri.FromFileSystemPath(Path.Combine(directory, "MathTests.implementation.scs")), newUri);

            var edits = changes.Where(change => change.IsTextDocumentEdit)
                .Select(change => change.TextDocumentEdit!)
                .ToList();

            var current = edits.Single(edit => edit.TextDocument.Uri == uri);
            Assert.Contains(current.Edits, edit => edit.NewText == string.Empty);

            var created = edits.Single(edit => edit.TextDocument.Uri == newUri);
            var content = Assert.Single(created.Edits).NewText;
            Assert.Contains("import Microsoft.VisualStudio.TestTools.UnitTesting;", content);
            Assert.Contains("implement MathTests", content);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
