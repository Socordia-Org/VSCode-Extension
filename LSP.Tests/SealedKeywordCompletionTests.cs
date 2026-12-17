using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// `sealed` is offered where a class is declared, next to `abstract`.
public class SealedKeywordCompletionTests
{
    [Fact]
    public void SealedIsOfferedAtTheTopLevel()
    {
        const string text = "public ";
        var labels = KeywordCompletion.ItemsFor([], text, text.Length)
            .Select(item => item.Label)
            .ToList();

        Assert.Contains("sealed", labels);
    }
}
