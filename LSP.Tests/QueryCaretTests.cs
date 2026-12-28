using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The caret in a query: at its source after `in`, at a clause, or outside a query. Read from the text alone.
public class QueryCaretTests
{
    [Fact]
    public void AfterIn_TheCaretIsAtTheSource()
    {
        const string source = "let r = from x in ";
        Assert.Equal(QueryCaret.Position.Source, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void AfterTheSource_TheCaretIsAtAClause()
    {
        const string source = "let r = from x in values ";
        Assert.Equal(QueryCaret.Position.Clause, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void AfterSelect_TheQueryIsClosed()
    {
        const string source = "let r = from x in values select x ";
        Assert.Equal(QueryCaret.Position.None, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void OutsideAQuery_NothingIsOffered()
    {
        const string source = "let r = values.";
        Assert.Equal(QueryCaret.Position.None, QueryCaret.At(source, source.Length));
    }
}
