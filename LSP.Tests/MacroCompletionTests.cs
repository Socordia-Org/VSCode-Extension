using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class MacroCompletionTests
{
    [Fact]
    public void AfterHash_OffersBuiltInMacros()
    {
        const string source = "func main() { # }";
        var offset = source.IndexOf('#') + 1;
        var text = source;

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\macros.scs", text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\macros.scs"), unit);

        Assert.True(MacroCompletion.IsMacroCall(text, offset));

        var labels = MacroCompletion.GetItems(buffers, unit, [])
            .Select(item => item.Label)
            .ToList();

        Assert.Contains("concatId", labels);
        Assert.Contains("generateId", labels);
        Assert.Contains("unroll", labels);
        Assert.Contains("nameof", labels);
    }

    // A macro of a referenced library is offered only when that library's namespace is imported, while the built-in
    // macros are always offered.
    [Fact]
    public void LibraryMacro_IsOfferedOnlyWhenItsNamespaceIsImported()
    {
        const string source = "import Other.Lib;\nfunc main() { # }";
        var offset = source.IndexOf('#') + 1;

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\main.scs"), unit);

        var libraryMacros = CompilationUnit.FromText("lib.scs", "macro libMacro() { }")
            .Declarations.Children.OfType<MacroDeclaration>();

        Assert.True(MacroCompletion.IsMacroCall(source, offset));

        var labels = MacroCompletion.GetItems(buffers.GetBuffers(), unit, libraryMacros, "Socordia.Base")
            .Select(item => item.Label)
            .ToList();

        Assert.DoesNotContain("libMacro", labels);
        Assert.Contains("concatId", labels);
    }
}
