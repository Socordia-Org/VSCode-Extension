using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC036: a value read by a name that nothing declares is reported. A name declared anywhere in the document is known.
public class UnknownVariableTests
{
    private static IReadOnlyList<Finding> Run(string text, Func<string, IEnumerable<string>>? namesInModule = null)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], namesInModule, units: [unit]);
        new UnknownVariableAnalyzer().Analyze(context);

        return context.Findings;
    }

    // A library reference that provides `print` in the implicit System module and `Console` in an imported module.
    private static IEnumerable<string> Library(string module) => module switch
    {
        "System" => ["print"],
        "System.IO" => ["Console"],
        _ => []
    };

    // The implicit System module provides `Console`, so a read of it is known without an import.
    [Fact]
    public void ImplicitSystemName_IsKnownWithoutAnImport()
    {
        var assembly = typeof(System.Console).Assembly.Location;
        var names = SocordiaC.Analysis.LibraryNames.In("System", [assembly]).ToList();

        Assert.Contains("Console", names);
    }

    // A name a referenced library declares is known, so a call to it is not reported.
    [Fact]
    public void NameFromAReferencedLibrary_IsNotReported()
    {
        Assert.Empty(Run("import System.IO;\nfunc main() -> none {\n    print(\"hi\");\n    let c = Console;\n}\n", Library));
    }

    // A local is visible only in the function that declares it, so a read in another function is reported.
    [Fact]
    public void LocalOfAnotherFunction_IsReported()
    {
        var finding = Assert.Single(Run("func first() -> none {\n    let secret = 1;\n}\n\nfunc second() -> none {\n    let y = secret;\n}\n"));

        Assert.Equal("secret", finding.Data);
    }

    // A local is visible only after its declaration, so a read before it is reported.
    [Fact]
    public void UseBeforeTheDeclaration_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    let y = count;\n    let count = 1;\n}\n"));

        Assert.Equal("count", finding.Data);
    }

    // The initializer does not see the binding it creates, so `x` in `let x = x + 1` is not declared yet.
    [Fact]
    public void SelfReferencingInitializer_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    let x = x + 1;\n}\n"));

        Assert.Equal("x", finding.Data);
    }

    // A local declared in an inner block is not visible after that block.
    [Fact]
    public void LocalOfAnInnerBlock_IsNotVisibleOutside()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    if true {\n        let inner = 1;\n    }\n    let y = inner;\n}\n"));

        Assert.Equal("inner", finding.Data);
    }

    // A call of a function that nothing declares is reported under the name of the function.
    [Fact]
    public void CallOfAnUndeclaredFunction_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    missingFunction(1);\n}\n"));

        Assert.Equal("missingFunction", finding.Data);
    }

    // A function declared in the document is visible to a call in another function.
    [Fact]
    public void CallOfADeclaredFunction_IsNotReported()
    {
        Assert.Empty(Run("func helper(x: i32) -> none {\n}\n\nfunc main() -> none {\n    helper(1);\n}\n"));
    }

    // A field of the class is visible by its bare name inside the class's own method.
    [Fact]
    public void ClassField_IsVisibleInsideItsMethod()
    {
        Assert.Empty(Run("class Counter\n{\n    let count: i32;\n    func Read() -> i32\n    {\n        return count;\n    }\n}\n"));
    }

    // A name another document declares is known through the semantic model the host provides.
    [Fact]
    public void NameDeclaredInAnotherDocument_IsKnownThroughTheSemanticModel()
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs",
            "func main() -> none {\n    let y = helper;\n}\n");
        var context = new AnalysisContext(unit, _ => [], units: [unit])
        {
            Semantic = new FakeSemanticModel(["helper"])
        };
        new UnknownVariableAnalyzer().Analyze(context);

        Assert.Empty(context.Findings);
    }

    private sealed class FakeSemanticModel(IEnumerable<string> declared) : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
            declared.Contains(name) ? [(@"C:\project\other.scs", (0, name.Length))] : [];

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) => [];
    }

    [Fact]
    public void NameNoReferenceProvides_IsStillReported()
    {
        var finding = Assert.Single(Run("import System.IO;\nfunc main() -> none {\n    let c = missing;\n}\n", Library));

        Assert.Equal("missing", finding.Data);
    }

    [Fact]
    public void ReadOfAnUndeclaredName_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    let y = missing + 1;\n}\n"));

        Assert.Equal("SOC036", finding.Descriptor.Id);
        Assert.Equal("missing", finding.Data);
    }

    [Fact]
    public void ReadOfADeclaredLocal_IsNotReported()
    {
        Assert.Empty(Run("func main() -> none {\n    let count = 1;\n    let y = count + 1;\n}\n"));
    }

    [Fact]
    public void ReadOfAParameter_IsNotReported()
    {
        Assert.Empty(Run("func main(count: i32) -> i32 {\n    return count + 1;\n}\n"));
    }

    // `self` and `super` are keywords, not names that a declaration has to introduce.
    [Fact]
    public void SelfAndSuper_AreNotReported()
    {
        Assert.Empty(Run("class Dog : Animal\n{\n    override func Kind() -> string\n    {\n        return self.Sound();\n    }\n}\n"));
    }
}
