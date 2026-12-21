using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC038: `self` and `super` are reported where they have nothing to refer to.
public class SelfReceiverTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new SelfReceiverAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void SelfOutsideAMember_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    let x = self;\n}\n"));

        Assert.Equal("SOC038", finding.Descriptor.Id);
        Assert.Equal("self", finding.Data);
    }

    [Fact]
    public void SelfInsideAClassMember_IsNotReported()
    {
        Assert.Empty(Run("class Dog\n{\n    func Name() -> string\n    {\n        return self.Name();\n    }\n}\n"));
    }

    [Fact]
    public void SuperInAClassWithoutABaseClass_IsReported()
    {
        var finding = Assert.Single(Run("class Dog\n{\n    func Kind() -> string\n    {\n        return super.Kind();\n    }\n}\n"));

        Assert.Equal("super", finding.Data);
    }

    [Fact]
    public void SuperInAClassWithABaseClass_IsNotReported()
    {
        Assert.Empty(Run("class Dog : Animal\n{\n    override func Kind() -> string\n    {\n        return super.Kind();\n    }\n}\n"));
    }
}
