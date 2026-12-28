using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Each query keyword documents its form and an example, so the hover on it explains what the clause does.
public class QueryKeywordDocumentationTests
{
    [Theory]
    [InlineData("from")]
    [InlineData("where")]
    [InlineData("let")]
    [InlineData("select")]
    [InlineData("orderby")]
    [InlineData("join")]
    [InlineData("group")]
    [InlineData("distinct")]
    [InlineData("skip")]
    [InlineData("take")]
    [InlineData("reverse")]
    [InlineData("chunk")]
    [InlineData("collect")]
    [InlineData("aggregate")]
    public void QueryKeyword_HasDocumentationWithAnExample(string keyword)
    {
        var documentation = KeywordDocumentation.For(keyword);

        Assert.NotNull(documentation);
        Assert.Contains("Example:", documentation);
    }
}
