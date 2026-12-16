using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC028: an await in a function that is not async.
public class AwaitOutsideAsyncTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []);
        new AwaitOutsideAsyncAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void AwaitInAPlainFunction_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    let x = await System.Threading.Tasks.Task::Delay(1);\n}\n"));

        Assert.Equal("SOC028", finding.Descriptor.Id);
    }

    [Fact]
    public void AwaitInAnAsyncFunction_IsNotReported()
    {
        Assert.Empty(Run(
            "async func Run(): System.Threading.Tasks.Task {\n    await System.Threading.Tasks.Task::Delay(1);\n    return;\n}\n"));
    }

    // Only the plain function is reported; the async function beside it, with its own await, stays silent.
    [Fact]
    public void OnlyThePlainFunctionWithAnAwait_IsReported()
    {
        var findings = Run(
            "func Plain() {\n    let x = await System.Threading.Tasks.Task::Delay(1);\n}\n"
            + "async func Work(): System.Threading.Tasks.Task {\n    await System.Threading.Tasks.Task::Delay(1);\n    return;\n}\n");

        var finding = Assert.Single(findings);
        Assert.Equal("SOC028", finding.Descriptor.Id);
    }
}
