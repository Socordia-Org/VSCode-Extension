using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A selected query is explained clause by clause, in the order written, with the part of the selection each one reads.
public class SelectionExplainerTests
{
    [Fact]
    public void SelectedQuery_ExplainsEachClauseInOrder()
    {
        var explanation = SelectionExplainer.Explain("from x in values where x > 1 select x");

        var from = explanation.IndexOf("**from**", StringComparison.Ordinal);
        var where = explanation.IndexOf("**where**", StringComparison.Ordinal);
        var select = explanation.IndexOf("**select**", StringComparison.Ordinal);

        Assert.True(from >= 0 && from < where && where < select);
    }

    [Fact]
    public void SelectedClause_ExplainsOnlyThatClause()
    {
        var explanation = SelectionExplainer.Explain("where x > 1");

        Assert.Contains("**where**", explanation);
        Assert.DoesNotContain("**select**", explanation);
    }

    [Fact]
    public void SelectionWithoutAClause_SaysItIsAnExpression()
    {
        var explanation = SelectionExplainer.Explain("a + b");

        Assert.Contains("does not start with a query clause", explanation);
    }

    [Fact]
    public void EmptySelection_AsksForASelection()
    {
        Assert.Equal("Select a part of a query to explain it.", SelectionExplainer.Explain("   "));
    }
}
