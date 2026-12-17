using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC029: a class that names a sealed class as its base class.
public class SealedBaseTests
{
    private static CompilationUnit Parse(string text)
    {
        var buffers = new BufferManager();
        return new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
    }

    private static IReadOnlyList<Finding> Run(string text)
    {
        var unit = Parse(text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new SealedBaseAnalyzer().Analyze(context);
        return context.Findings;
    }

    [Fact]
    public void SealedBase_IsReported()
    {
        const string text = """
            public sealed class Leaf
            {
            }

            public class Child : Leaf
            {
            }
            """;

        var finding = Assert.Single(Run(text));

        Assert.Equal("SOC029", finding.Descriptor.Id);
        Assert.Contains("cannot inherit from sealed class 'Leaf'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OrdinaryBase_IsNotReported()
    {
        const string text = """
            public class Animal
            {
            }

            public class Dog : Animal
            {
            }
            """;

        Assert.Empty(Run(text));
    }
}
