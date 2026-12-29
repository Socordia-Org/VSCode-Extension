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
    public void RegexParameter_IsRecognisedAndAPlainStringIsNot()
    {
        const string source = """
            module App;

            func is_match(@StringSyntax("Regex") pattern: string, text: string) -> bool {
                return true;
            }
            """;
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\app.scs", source);
        var function = unit.Declarations.Children.OfType<Socordia.CodeAnalysis.AST.Declarations.FunctionDefinition>()
            .Single();

        Assert.True(StringSyntaxCompletion.IsRegexParameter(function, 0));
        Assert.False(StringSyntaxCompletion.IsRegexParameter(function, 1));
    }

    [Fact]
    public void RegexCompletion_OffersTheRegexConstructs()
    {
        var labels = RegexCompletion.GetItems().Select(item => item.Label).ToList();

        Assert.Contains("\\d", labels);
        Assert.Contains("\\b", labels);
        Assert.Contains("(?<name>group)", labels);
    }

    [Fact]
    public void InsideAnotherCallerMarker_IsNotASyntaxName()
    {
        const string source = "func f(@CallerArgumentName(\"val) name: string = \"\") { }";
        var offset = source.IndexOf("val", StringComparison.Ordinal) + 3;

        Assert.False(StringSyntaxCompletion.IsStringSyntaxName(source, offset));
    }
}
