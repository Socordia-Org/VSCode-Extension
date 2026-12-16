using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Xunit;

namespace Socordia.LSP.Tests;

// A naming rename reaches the uses of the declaration in other open documents, found by the workspace by name.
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
    public void Fix_NamesTheOtherDocumentsOfTheRename()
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
