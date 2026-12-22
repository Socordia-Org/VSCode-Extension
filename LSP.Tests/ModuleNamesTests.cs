using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A star in an import covers the modules below the path: the ones the open documents declare and the namespaces of
// the referenced libraries.
public class ModuleNamesTests
{
    private static CompilationUnit Parse(string path, string text)
    {
        var buffers = new BufferManager();

        return new DocumentParser(buffers, _ => []).Parse(path, text.Replace("\r\n", "\n"));
    }

    private static CompilationUnit Unit(string text) => Parse(@"C:\project\use.scs", text);

    [Fact]
    public void WildcardImport_CoversTheModulesOfTheOpenDocuments()
    {
        var library = Parse(@"C:\project\lib.scs", """
            module Lib.Sub;

            func answer() -> i32 { return 42; }
            """);

        var use = Unit("import Lib.*;\n");

        Assert.Contains("Lib.Sub", ModuleNames.ImportedModules(use, [library, use]));
    }

    [Fact]
    public void WildcardImport_DoesNotCoverASiblingWithTheSamePrefix()
    {
        var sibling = Parse(@"C:\project\sibling.scs", """
            module Library;

            func answer() -> i32 { return 42; }
            """);

        var use = Unit("import Lib.*;\n");

        Assert.DoesNotContain("Library", ModuleNames.ImportedModules(use, [sibling, use]));
    }

    [Fact]
    public void PlainImport_DoesNotCoverTheModulesBelow()
    {
        var library = Parse(@"C:\project\lib.scs", """
            module Lib.Sub;

            func answer() -> i32 { return 42; }
            """);

        var use = Unit("import Lib;\n");

        var imports = ModuleNames.ImportedModules(use, [library, use]);

        Assert.Contains("Lib", imports);
        Assert.DoesNotContain("Lib.Sub", imports);
    }

    // The namespaces below the path are only known from the referenced libraries.
    [Fact]
    public void WildcardImport_CoversTheNamespacesOfTheLibraries()
    {
        ModuleNamesLink.Connect();
        var use = Unit("import Socordia.LSP.Tests.Library.*;\n");

        var imports = ModuleNames.ImportedModules(use, [use], [typeof(Library.Deep.Globals).Assembly.Location]);

        Assert.Contains("Socordia.LSP.Tests.Library.Deep", imports);
    }

    [Fact]
    public void NamespacesOf_ExpandsWildcardImports()
    {
        ModuleNamesLink.Connect();
        var use = Unit("import Socordia.LSP.Tests.Library.*;\n");

        var namespaces = ModuleNames.NamespacesOf(use, [typeof(Library.Deep.Globals).Assembly.Location]);

        Assert.Contains("Socordia.LSP.Tests.Library", namespaces);
        Assert.Contains("Socordia.LSP.Tests.Library.Deep", namespaces);
    }

    [Fact]
    public void WithoutAssemblies_TheLibraryNamespacesStayOut()
    {
        var use = Unit("import Socordia.LSP.Tests.Library.*;\n");

        var imports = ModuleNames.ImportedModules(use, [use]);

        Assert.DoesNotContain("Socordia.LSP.Tests.Library.Deep", imports);
    }

    [Fact]
    public void ImportPathsOfANode_ReadsTheImportsOfItsDocument()
    {
        var unit = Unit("import A.B;\nimport C.*;\nfunc main() { }\n");
        AstNode node = unit.Declarations.Children.Last();

        var imports = ModuleNames.ImportPathsOf(node);

        Assert.Equal(2, imports.Count);
        Assert.Equal(("A.B", false), imports[0]);
        Assert.Equal(("C", true), imports[1]);
    }

    [Fact]
    public void ImportPathsOfANode_FlattensADeepDottedPath()
    {
        var unit = Unit("import A.B.C.D;\nfunc main() { }\n");
        AstNode node = unit.Declarations.Children.Last();

        Assert.Equal("A.B.C.D", Assert.Single(ModuleNames.ImportPathsOf(node)).Path);
    }

    [Fact]
    public void ExpandImport_AddsOnlyNamespacesBelowAWildcard()
    {
        string[] known = ["Lib", "Lib.Sub", "Library", "Other"];

        Assert.Equal(["Lib"], ModuleNames.Expand(("Lib", false), known));
        Assert.Equal(["Lib", "Lib.Sub"], ModuleNames.Expand(("Lib", true), known));
        Assert.Empty(ModuleNames.Expand(("", true), known));
    }

    // `System` is imported implicitly, so a document without an import still reaches its names.
    [Fact]
    public void SystemIsAlwaysImported()
    {
        Assert.Contains(ModuleNames.ImplicitSystem, ModuleNames.ImportedModules(Unit("func main() { }\n"), []));
    }

    // The base library modules are imported implicitly, so a document without an import reaches their units, macros,
    // mixins, tags and extension methods.
    [Fact]
    public void BaseLibraryModules_AreImportedWithoutAnImportStatement()
    {
        var unit = Unit("func main() { }\n");

        foreach (var module in ModuleNames.DefaultImports)
        {
            Assert.Contains(module, ModuleNames.ImportsOf(unit));
            Assert.Contains(module, ModuleNames.NamespacesOf(unit, []));
            Assert.Contains(module, ModuleNames.ImportedModules(unit, [unit]));
        }
    }
}
