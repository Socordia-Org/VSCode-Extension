using System.Text;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A chain of calls `a.B().C()` is offered as one call per line, indented below the line the chain starts on.
public class BreakChainedCallsTests
{
    private static string? Refactor(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var fix = new BreakChainedCallsRefactoring().Refactor(unit, text);
        if (fix is null)
            return null;

        var result = new StringBuilder(text);
        foreach (var change in fix.Changes.OrderByDescending(change => change.Start))
            result.Remove(change.Start, change.End - change.Start).Insert(change.Start, change.NewText);

        return result.ToString();
    }

    [Fact]
    public void ChainOfCalls_IsBrokenOntoSeparateLines()
    {
        Assert.Equal("""
            let r = person
                .WithName("Ada")
                .WithAge(36)
                .Build();
            """,
            Refactor("""
                let r = person.WithName("Ada").WithAge(36).Build();
                """));
    }

    [Fact]
    public void ChainInsideAnIndentedFunction_KeepsTheIndentation()
    {
        Assert.Equal("""
            func main()
            {
                let r = person
                    .WithName("Ada")
                    .Build();
            }
            """,
            Refactor("""
                func main()
                {
                    let r = person.WithName("Ada").Build();
                }
                """));
    }

    [Fact]
    public void PlainMemberAccess_IsNotChanged()
    {
        Assert.Null(Refactor("let r = person.WithName;"));
    }

    [Fact]
    public void SingleCall_IsNotChanged()
    {
        Assert.Null(Refactor("let r = person.WithName(\"Ada\");"));
    }

    [Fact]
    public void AlreadyBrokenChain_IsNotChanged()
    {
        Assert.Null(Refactor("""
            let r = person
                .WithName("Ada")
                .Build();
            """));
    }
}

public class BreakChainedCallsRegistrationTests
{
    [Fact]
    public void BreakChainedCalls_IsOfferedByTheRegistry()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Refactorings, refactoring => refactoring is BreakChainedCallsRefactoring);
    }
}
