using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC027: an if or while whose condition is the literal true or false.
public class ConstantConditionTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []);
        new ConstantConditionAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void IfWithLiteralTrue_IsReported_AsAlwaysTrue()
    {
        var finding = Assert.Single(Run("func Run() {\n    if (true) {\n        return 1;\n    }\n}\n"));

        Assert.Equal("SOC027", finding.Descriptor.Id);
        Assert.Equal("true", finding.Data);
    }

    [Fact]
    public void WhileWithLiteralFalse_IsReported_AsAlwaysFalse()
    {
        var finding = Assert.Single(Run("func Run() {\n    while (false) {\n        return 1;\n    }\n}\n"));

        Assert.Equal("false", finding.Data);
    }

    [Fact]
    public void ConditionFromAVariable_IsNotReported()
    {
        Assert.Empty(Run("func Run(flag: bool) {\n    if (flag) {\n        return 1;\n    }\n}\n"));
    }
}
