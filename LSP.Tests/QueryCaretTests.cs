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

    // A clause comes after the source and before the select: after a where, the caret is still at a clause.
    [Fact]
    public void AfterAWhereClause_TheCaretIsStillAtAClause()
    {
        const string source = "let r = from x in values where x > 1 ";
        Assert.Equal(QueryCaret.Position.Clause, QueryCaret.At(source, source.Length));
    }

    // `aggregate sum` ends the query with its value like a select, so no clause fits after it.
    [Fact]
    public void AfterAggregate_TheQueryIsClosed()
    {
        const string source = "let r = from x in values aggregate sum ";
        Assert.Equal(QueryCaret.Position.None, QueryCaret.At(source, source.Length));
    }

    // The index of `from item at index` is part of the header, so the caret after `in` is still at the source.
    [Fact]
    public void AfterTheIndexAndIn_TheCaretIsAtTheSource()
    {
        const string source = "let r = from x at i in ";
        Assert.Equal(QueryCaret.Position.Source, QueryCaret.At(source, source.Length));
    }

    // An `orderby` comes after the where and before the select, so the caret after it is still at a clause.
    [Fact]
    public void AfterAnOrderbyKey_TheCaretIsStillAtAClause()
    {
        const string source = "let r = from x in values orderby x descending ";
        Assert.Equal(QueryCaret.Position.Clause, QueryCaret.At(source, source.Length));
    }

    // `into` continues the query over its result, so after `select x into y ` a clause fits again.
    [Fact]
    public void AfterIntoName_TheCaretIsAtAClauseAgain()
    {
        const string source = "let r = from x in values select x into y ";
        Assert.Equal(QueryCaret.Position.Clause, QueryCaret.At(source, source.Length));
    }

    // Once the select has started, its value is an expression and no clause fits any more.
    [Fact]
    public void InsideTheSelectValue_NoClauseIsOffered()
    {
        const string source = "let r = from x in values select x + ";
        Assert.Equal(QueryCaret.Position.None, QueryCaret.At(source, source.Length));
    }

    // A query on the next line is read from that line, so the clauses of an earlier query do not leak into it.
    [Fact]
    public void ClausesOfAnEarlierLine_DoNotLeakIntoANewQuery()
    {
        const string source = "let r = from x in values select x;\nlet s = from y in ";
        Assert.Equal(QueryCaret.Position.Source, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void OutsideAQuery_NothingIsOffered()
    {
        const string source = "let r = values.";
        Assert.Equal(QueryCaret.Position.None, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void AfterCollect_TheCaretIsAtACollectionName()
    {
        const string source = "let r = from x in values collect ";
        Assert.Equal(QueryCaret.Position.Collection, QueryCaret.At(source, source.Length));
    }

    [Fact]
    public void AfterCollectMut_TheCaretIsAtACollectionName()
    {
        const string source = "let r = from x in values collect mut ";
        Assert.Equal(QueryCaret.Position.Collection, QueryCaret.At(source, source.Length));
    }}
