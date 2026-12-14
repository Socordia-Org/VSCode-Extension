using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// While typing an import path the editor offers the next segment and, behind a path, the star that imports every
// namespace below it.
public class ImportCompletionTests
{
    private static ImportStatement Import(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\use.scs", text.Replace("\r\n", "\n"));

        return unit.Declarations.Children.OfType<ImportStatement>().First();
    }

    private static List<string> Labels(string text, params string[] assemblies) =>
        [.. new ImportCompletionScope().GetItems(Import(text), assemblies).Select(item => item.Label ?? string.Empty)];

    // The namespaces below the path come from the project's libraries, so a wildcard import can be written there too.
    [Fact]
    public void NextSegment_ComesFromTheLibrariesOfTheProject()
    {
        var labels = Labels("import Socordia.LSP.Tests.Library;\n",
            typeof(Library.Deep.Globals).Assembly.Location);

        Assert.Contains("Deep", labels);
    }

    [Fact]
    public void NextSegment_ComesFromTheCoreLibraries()
    {
        Assert.Contains("Text", Labels("import System;\n"));
    }

    // Behind a path a star fits, because `Path.*` imports the namespaces below it.
    [Fact]
    public void Star_IsOfferedBehindAPath()
    {
        Assert.Contains("*", Labels("import System;\n"));
    }
}
