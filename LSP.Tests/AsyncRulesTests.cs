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
    public void AsyncIteratorWithYieldReturn_IsNotReported()
    {
        var findings = Run(new AsyncWithoutAwaitAnalyzer(),
            "import System.Collections.Generic;\n"
            + "async func Values(): IAsyncEnumerable<i32> {\n    yield return 1;\n}\n");

        Assert.Empty(findings);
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
        Assert.Contains(registry.FixesFor("SOC024"), fix => fix is AsyncWithoutAwaitCodeFix);
    }

    [Fact]
    public void AsyncWithoutAwaitFix_RemovesTheModifier_AndReturnsACompletedTask()
    {
        const string text = "async func Work(): System.Threading.Tasks.Task {\n    return;\n}\n";
        var finding = Assert.Single(Run(new AsyncWithoutAwaitAnalyzer(), text));

        var fix = Assert.Single(new AsyncWithoutAwaitCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Equal(
            "func Work(): System.Threading.Tasks.Task {\n    return System.Threading.Tasks.Task::get_CompletedTask();\n}\n",
            updated);
    }

    [Fact]
    public void AsyncWithoutAwaitFix_WrapsReturnValuesForGenericTask()
    {
        const string text = "async func Work(): System.Threading.Tasks.Task<i32> {\n    return 42;\n}\n";
        var finding = Assert.Single(Run(new AsyncWithoutAwaitAnalyzer(), text));

        var fix = Assert.Single(new AsyncWithoutAwaitCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Equal(
            "func Work(): System.Threading.Tasks.Task<i32> {\n    return System.Threading.Tasks.Task::FromResult(42);\n}\n",
            updated);
    }

    [Fact]
    public void AsyncWithoutAwaitFix_WrapsReturnValuesForGenericValueTask()
    {
        const string text = "async func Work(): System.Threading.Tasks.ValueTask<i32> {\n    return 7;\n}\n";
        var finding = Assert.Single(Run(new AsyncWithoutAwaitAnalyzer(), text));

        var fix = Assert.Single(new AsyncWithoutAwaitCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Equal(
            "func Work(): System.Threading.Tasks.ValueTask<i32> {\n    return System.Threading.Tasks.ValueTask::FromResult(7);\n}\n",
            updated);
    }

    [Fact]
    public void AsyncWithoutAwaitFix_AddsReturnWhenTheBodyFallsThrough()
    {
        const string text = "async func Work(): System.Threading.Tasks.Task {\n    let x: i32 = 1;\n}\n";
        var finding = Assert.Single(Run(new AsyncWithoutAwaitAnalyzer(), text));

        var fix = Assert.Single(new AsyncWithoutAwaitCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Equal(
            "func Work(): System.Threading.Tasks.Task {\n    let x: i32 = 1;\n    return System.Threading.Tasks.Task::get_CompletedTask();\n}\n",
            updated);
    }

    [Fact]
    public void AsyncWithoutAwaitFix_ReplacesNestedBareReturnAndAddsFallthroughReturn()
    {
        const string text = "async func Work(): System.Threading.Tasks.ValueTask {\n    if (true) {\n        return;\n    }\n}\n";
        var finding = Assert.Single(Run(new AsyncWithoutAwaitAnalyzer(), text));

        var fix = Assert.Single(new AsyncWithoutAwaitCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Equal(
            "func Work(): System.Threading.Tasks.ValueTask {\n    if (true) {\n        return System.Threading.Tasks.ValueTask::new();\n    }\n    return System.Threading.Tasks.ValueTask::new();\n}\n",
            updated);
    }

    private static string Apply(string text, IReadOnlyList<TextChange> changes)
    {
        var updated = text;
        foreach (var change in changes.OrderByDescending(change => change.Start))
        {
            updated = updated.Remove(change.Start, change.End - change.Start)
                .Insert(change.Start, change.NewText);
        }

        return updated;
    }
}
