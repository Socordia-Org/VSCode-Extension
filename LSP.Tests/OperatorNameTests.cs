using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC033: an operator function must use a name the language maps to a runtime operator.
public class OperatorNameTests
{
    private static IReadOnlyList<Finding> Run(IDiagnosticAnalyzer analyzer, string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []);
        analyzer.Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void OperatorWithAnUnknownName_IsReported()
    {
        var findings = Run(new UnknownOperatorNameAnalyzer(),
            "operator func plusish(lhs: i32, rhs: i32) -> i32 {\n    return lhs;\n}\n");

        var finding = Assert.Single(findings);
        Assert.Equal("SOC033", finding.Descriptor.Id);
        Assert.Equal("plusish", finding.Data);
    }

    [Fact]
    public void OperatorWithAKnownName_IsNotReported()
    {
        var findings = Run(new UnknownOperatorNameAnalyzer(),
            "operator func add(lhs: i32, rhs: i32) -> i32 {\n    return lhs;\n}\n");

        Assert.Empty(findings);
    }

    [Fact]
    public void OperatorNameRule_IsRegisteredAsBuiltIn()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Analyzers, analyzer => analyzer is UnknownOperatorNameAnalyzer);
    }
}

public class OperatorNameCompletionTests
{
    [Fact]
    public void CaretAfterOperatorFunc_IsAnOperatorName()
    {
        const string text = "operator func ";

        Assert.True(OperatorNameCompletion.IsOperatorName(text, text.Length));
    }

    [Fact]
    public void CaretInsideTheTypedNameOfAnOperatorFunc_IsAnOperatorName()
    {
        const string text = "operator func ad";

        Assert.True(OperatorNameCompletion.IsOperatorName(text, text.Length));
    }

    [Fact]
    public void CaretInAnOrdinaryFunctionName_IsNotAnOperatorName()
    {
        const string text = "func ad";

        Assert.False(OperatorNameCompletion.IsOperatorName(text, text.Length));
    }

    [Fact]
    public void Completion_OffersTheNamesThatAreOverloadable()
    {
        var labels = OperatorNameCompletion.GetItems().Select(item => item.Label).ToList();

        Assert.Contains("add", labels);
        Assert.Contains("less_than", labels);
        Assert.Contains("implicit", labels);
        Assert.DoesNotContain("plusish", labels);
    }
}
