using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC024: an async function that never awaits can be synchronous; report it in the editor as well as the build.
public class AsyncRulesTests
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
    public void AsyncFunctionWithoutAwait_IsReported()
    {
        var findings = Run(new AsyncWithoutAwaitAnalyzer(),
            "async func Work() -> System.Threading.Tasks.Task {\n    return;\n}\n");

        var finding = Assert.Single(findings);
        Assert.Equal("SOC024", finding.Descriptor.Id);
        Assert.Equal("Work", finding.Data);
    }

    [Fact]
    public void AsyncFunctionWithAwait_IsNotReported()
    {
        var findings = Run(new AsyncWithoutAwaitAnalyzer(),
            "async func Work() -> System.Threading.Tasks.Task {\n"
            + "    await System.Threading.Tasks.Task::Delay(1);\n    return;\n}\n");

        Assert.Empty(findings);
    }

    [Fact]
    public void AsyncWithoutAwait_IsRegisteredAsBuiltIn()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Analyzers, analyzer => analyzer is AsyncWithoutAwaitAnalyzer);
    }
}
