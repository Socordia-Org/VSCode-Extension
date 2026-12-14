using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Xunit;

namespace Socordia.LSP.Tests;

// Every level of a message or a rule keeps its meaning in the editor. A rule that only suggests something must not read
// as a defect, which is what publishing an info as an error does.
public class SeverityMapTests
{
    [Theory]
    [InlineData(MessageSeverity.Error, DiagnosticSeverity.Error)]
    [InlineData(MessageSeverity.Warning, DiagnosticSeverity.Warning)]
    [InlineData(MessageSeverity.Info, DiagnosticSeverity.Information)]
    [InlineData(MessageSeverity.Hint, DiagnosticSeverity.Hint)]
    public void Level_IsKept(MessageSeverity from, DiagnosticSeverity expected)
    {
        Assert.Equal(expected, SeverityMap.Of(from));
    }

    // Mixing `+` and `*` without parentheses is a readability problem, so the rule warns.
    [Fact]
    public void MixedOperators_IsAWarning()
    {
        Assert.Equal(MessageSeverity.Warning, MixedOperatorsAnalyzer.Descriptor.Severity);
    }
}