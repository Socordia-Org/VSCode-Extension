using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC037: assigning to a `let` binding is reported, because only `let mut` may change its value.
public class ImmutableAssignmentTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new ImmutableAssignmentAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void AssignmentToAPlainLet_IsReported()
    {
        var finding = Assert.Single(Run("func main() -> none {\n    let count = 1;\n    count = 2;\n}\n"));

        Assert.Equal("SOC037", finding.Descriptor.Id);
        Assert.Equal("count", finding.Data);
    }

    [Fact]
    public void AssignmentToALetMut_IsNotReported()
    {
        Assert.Empty(Run("func main() -> none {\n    let mut count = 1;\n    count = 2;\n}\n"));
    }

    // A parameter is not a `let` binding, so the rule does not judge its assignments.
    [Fact]
    public void AssignmentToAParameter_IsNotReported()
    {
        Assert.Empty(Run("func main(count: i32) -> none {\n    count = 2;\n}\n"));
    }

    // An assignment before the `let` is not to that binding, so it is not judged here.
    [Fact]
    public void AssignmentBeforeTheLet_IsNotReported()
    {
        Assert.Empty(Run("func main() -> none {\n    count = 2;\n    let count = 1;\n}\n"));
    }

    // A name declared twice in the function could mean either declaration, so it is not judged.
    [Fact]
    public void NameDeclaredTwice_IsNotReported()
    {
        Assert.Empty(Run("func main() -> none {\n    let count = 1;\n    let count = 2;\n    count = 3;\n}\n"));
    }
}
