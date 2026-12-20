using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC006: code that can never be reached because of an earlier jump, a constant branch or a loop that never ends.
public class UnreachableCodeTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []);
        new UnreachableCodeAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void CodeAfterReturn_IsReportedAsOneRange()
    {
        const string text = "func Run() {\n    return 1;\n    let x: i32 = 1;\n    let y: i32 = 2;\n}\n";
        var finding = Assert.Single(Run(text));

        Assert.Equal("SOC006", finding.Descriptor.Id);
        Assert.Equal("This code can never run because it follows a return.", finding.Message);
        Assert.Equal(
            (text.IndexOf("let x", StringComparison.Ordinal),
                text.IndexOf("let y", StringComparison.Ordinal) + "let y: i32 = 2;".Length),
            finding.Span);
    }

    [Fact]
    public void CodeAfterConditionalReturn_IsReachable()
    {
        Assert.Empty(Run("func Run(flag: bool) {\n    if (flag) {\n        return 1;\n    }\n    let x: i32 = 1;\n}\n"));
    }

    [Fact]
    public void CodeAfterIfWhoseBranchesAllReturn_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run(flag: bool) {\n    if (flag) {\n        return 1;\n    } else {\n        return 2;\n    }\n    let x: i32 = 1;\n}\n"));

        Assert.Contains("every branch of the 'if' above leaves the block", finding.Message);
    }

    [Fact]
    public void CodeAfterThrow_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    throw Exception::new(\"x\");\n    let x: i32 = 1;\n}\n"));

        Assert.Equal("This code can never run because it follows a throw.", finding.Message);
    }

    [Fact]
    public void CodeAfterBreakInLoopBody_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    while (true) {\n        break;\n        let x: i32 = 1;\n    }\n}\n"));

        Assert.Equal("This code can never run because it follows a break.", finding.Message);
    }

    [Fact]
    public void CodeAfterContinueInLoopBody_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    while (true) {\n        continue;\n        let x: i32 = 1;\n    }\n}\n"));

        Assert.Equal("This code can never run because it follows a continue.", finding.Message);
    }

    [Fact]
    public void CodeAfterYieldBreak_IsReported()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    yield break;\n    yield return 1;\n}\n"));

        Assert.Equal("This code can never run because it follows a yield break.", finding.Message);
    }

    [Fact]
    public void CodeAfterYieldReturn_IsReachable()
    {
        Assert.Empty(Run("func Run() {\n    yield return 1;\n    yield return 2;\n}\n"));
    }

    [Fact]
    public void WhileFalse_ReportsTheWholeBody_WithoutNestedFindings()
    {
        const string text = "func Run() {\n    while (false) {\n        return 1;\n        let x: i32 = 1;\n    }\n}\n";
        var finding = Assert.Single(Run(text));

        Assert.Equal("This code can never run because the condition of this 'while' is always false.", finding.Message);
        Assert.Equal(
            (text.IndexOf("return", StringComparison.Ordinal), text.IndexOf("let x", StringComparison.Ordinal) + "let x: i32 = 1;".Length),
            finding.Span);
    }

    [Fact]
    public void WhileTrueWithoutBreak_ReportsFollowingCode()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    while (true) {\n        let x: i32 = 1;\n    }\n    let y: i32 = 2;\n}\n"));

        Assert.Equal("This code can never run because the loop above never ends.", finding.Message);
    }

    [Fact]
    public void WhileTrueWithReachableBreak_AllowsFollowingCode()
    {
        Assert.Empty(Run(
            "func Run(flag: bool) {\n    while (true) {\n        if (flag) {\n            break;\n        }\n    }\n    let y: i32 = 2;\n}\n"));
    }

    [Fact]
    public void BreakInNestedLoop_DoesNotEndOuterLoop()
    {
        var finding = Assert.Single(Run(
            "func Run(flag: bool) {\n    while (true) {\n        while (true) {\n            break;\n        }\n    }\n    let y: i32 = 2;\n}\n"));

        Assert.Equal("This code can never run because the loop above never ends.", finding.Message);
    }

    [Fact]
    public void LabeledBreak_EndsOuterLoop()
    {
        Assert.Empty(Run(
            "func Run(flag: bool) {\n    outer: while (true) {\n        while (true) {\n            if (flag) {\n                break outer;\n            }\n        }\n    }\n    let y: i32 = 2;\n}\n"));
    }

    [Fact]
    public void DoWhileTrueWithoutBreak_ReportsFollowingCode()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    do {\n        let x: i32 = 1;\n    } while (true);\n    let y: i32 = 2;\n}\n"));

        Assert.Equal("This code can never run because the loop above never ends.", finding.Message);
    }

    [Fact]
    public void DoWhileTrueWithReachableBreak_AllowsFollowingCode()
    {
        Assert.Empty(Run(
            "func Run(flag: bool) {\n    do {\n        if (flag) {\n            break;\n        }\n    } while (true);\n    let y: i32 = 2;\n}\n"));
    }

    [Fact]
    public void TryFinallyWithReturn_ReportsFollowingCode()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    try {\n        let x: i32 = 1;\n    } finally {\n        return 1;\n    }\n    let y: i32 = 2;\n}\n"));

        Assert.Equal("This code can never run because the code above always leaves the block.", finding.Message);
    }

    [Fact]
    public void TryCatchAllReturning_ReportsFollowingCode()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    try {\n        return 1;\n    } catch (e: Exception) {\n        return 2;\n    }\n    let y: i32 = 2;\n}\n"));

        Assert.Equal("This code can never run because the code above always leaves the block.", finding.Message);
    }

    [Fact]
    public void TryCatchWithFallingThroughCatch_AllowsFollowingCode()
    {
        Assert.Empty(Run(
            "func Run() {\n    try {\n        return 1;\n    } catch (e: Exception) {\n    }\n    let y: i32 = 2;\n}\n"));
    }

    [Fact]
    public void IfTrue_ReportsElseBranch()
    {
        const string text =
            "func Run() {\n    if (true) {\n        return 1;\n    } else {\n        let x: i32 = 1;\n    }\n}\n";
        var finding = Assert.Single(Run(text));

        Assert.Equal("This code can never run because the condition of this 'if' is always true.", finding.Message);
        Assert.Equal(
            (text.IndexOf("let x", StringComparison.Ordinal), text.IndexOf("let x", StringComparison.Ordinal) + "let x: i32 = 1;".Length),
            finding.Span);
    }

    [Fact]
    public void IfFalse_ReportsThenBranch()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    if (false) {\n        let x: i32 = 1;\n    }\n}\n"));

        Assert.Equal("This code can never run because the condition of this 'if' is always false.", finding.Message);
    }

    [Fact]
    public void NegatedTrueCondition_ReportsThenBranch()
    {
        var finding = Assert.Single(Run(
            "func Run() {\n    if (!true) {\n        let x: i32 = 1;\n    }\n}\n"));

        Assert.Equal("This code can never run because the condition of this 'if' is always false.", finding.Message);
    }

    [Fact]
    public void ShortCircuitFalseAndUnknown_ReportsThenBranch()
    {
        var finding = Assert.Single(Run(
            "func Run(flag: bool) {\n    if (false && flag) {\n        let x: i32 = 1;\n    }\n}\n"));

        Assert.Equal("This code can never run because the condition of this 'if' is always false.", finding.Message);
    }

    [Fact]
    public void UnknownCondition_IsNotReported()
    {
        Assert.Empty(Run(
            "func Run(flag: bool) {\n    if (flag) {\n        return 1;\n    }\n    while (flag) {\n        return 1;\n    }\n    let x: i32 = 1;\n}\n"));
    }

    [Fact]
    public void UnreachableTag_IsAppliedOnlyToUnreachableCode()
    {
        var tags = DiagnosticTags.For("SOC006");

        Assert.NotNull(tags);
        Assert.Contains(DiagnosticTag.Unnecessary, tags!);
        Assert.Null(DiagnosticTags.For("SOC001"));
        Assert.Null(DiagnosticTags.For(null));
    }
}
