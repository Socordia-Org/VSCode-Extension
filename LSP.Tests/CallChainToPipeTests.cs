using System.Text;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A call chain `f(g(x, c), b)` is offered as the pipeline `x |> g(c) |> f(b)`.
public class CallChainToPipeTests
{
    private static string? Refactor(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var fix = new CallChainToPipeRefactoring().Refactor(unit, text);
        if (fix is null)
            return null;

        var result = new StringBuilder(text);
        foreach (var change in fix.Changes.OrderByDescending(change => change.Start))
            result.Remove(change.Start, change.End - change.Start).Insert(change.Start, change.NewText);

        return result.ToString();
    }

    [Fact]
    public void NestedCall_BecomesAPipeline()
    {
        Assert.Equal("let r = x |> g(c) |> f(b);",
            Refactor("let r = f(g(x, c), b);"));
    }

    [Fact]
    public void ChainOfThree_ReadsFromTheBottom()
    {
        Assert.Equal("let r = x |> g() |> h(1) |> f(b);",
            Refactor("let r = f(h(g(x), 1), b);"));
    }

    [Fact]
    public void PlainCall_IsNotRewritten()
    {
        Assert.Null(Refactor("let r = f(x, b);"));
    }
}

public class CallChainToPipeRegistrationTests
{
    [Fact]
    public void CallChainToPipe_IsOfferedByTheRegistry()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Refactorings, refactoring => refactoring is CallChainToPipeRefactoring);
    }
}
