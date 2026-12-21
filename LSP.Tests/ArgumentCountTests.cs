using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC041: a call to a function of the document must pass a number of arguments the function takes.
public class ArgumentCountTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new ArgumentCountAnalyzer().Analyze(context);

        return context.Findings;
    }

    private const string Add = "func add(a: i32, b: i32) -> i32\n{\n    return a;\n}\n\n";

    [Fact]
    public void TooFewArguments_IsReported()
    {
        var finding = Assert.Single(Run(Add + "func main() -> none {\n    add(1);\n}\n"));

        Assert.Equal("SOC041", finding.Descriptor.Id);
        Assert.Equal("add", finding.Data);
    }

    [Fact]
    public void TooManyArguments_IsReported()
    {
        Assert.Single(Run(Add + "func main() -> none {\n    add(1, 2, 3);\n}\n"));
    }

    [Fact]
    public void MatchingArguments_AreNotReported()
    {
        Assert.Empty(Run(Add + "func main() -> none {\n    add(1, 2);\n}\n"));
    }

    // A parameter with a default may be left out, so a call with only the required arguments is correct.
    [Fact]
    public void OptionalParameter_MayBeOmitted()
    {
        Assert.Empty(Run("func greet(name: string, times: i32 = 1) -> none\n{\n}\n\nfunc main() -> none {\n    greet(\"a\");\n}\n"));
    }

    // Two functions of the same name form an overload set, which is not judged here.
    [Fact]
    public void OverloadedFunction_IsNotJudged()
    {
        Assert.Empty(Run(Add + "func add(a: i32) -> i32\n{\n    return a;\n}\n\nfunc main() -> none {\n    add(1);\n}\n"));
    }
}
