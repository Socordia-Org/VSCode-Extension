using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class StringSyntaxCompletionTests
{
    [Fact]
    public void InsideStringSyntax_OffersTheSyntaxNames()
    {
        const string source = "func f(@StringSyntax(\"Re) pattern: string) { }";
        var offset = source.IndexOf("Re", StringComparison.Ordinal) + 2;

        Assert.True(StringSyntaxCompletion.IsStringSyntaxName(source, offset));
        Assert.Contains("Regex", StringSyntaxCompletion.GetItems().Select(item => item.Label));
    }

    [Fact]
    public void InsideAnotherCallerMarker_IsNotASyntaxName()
    {
        const string source = "func f(@CallerArgumentName(\"val) name: string = \"\") { }";
        var offset = source.IndexOf("val", StringComparison.Ordinal) + 3;

        Assert.False(StringSyntaxCompletion.IsStringSyntaxName(source, offset));
    }
}
