using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The operators of an index position explain what they select, with an example, so the hover on them says more than
// the bare symbol.
public class IndexOperatorDocumentationTests
{
    [Theory]
    [InlineData("^")]
    [InlineData("..")]
    [InlineData("..<")]
    public void IndexOperator_HasDocumentationWithAnExample(string operatorText)
    {
        var documentation = KeywordDocumentation.ForOperator(operatorText);

        Assert.NotNull(documentation);
        Assert.Contains("values[", documentation);
    }

    [Fact]
    public void ExclusiveRange_HasItsOwnDocumentation()
    {
        Assert.NotEqual(KeywordDocumentation.ForOperator(".."), KeywordDocumentation.ForOperator("..<"));
    }
}
