using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC025: a type that no document of the project uses. It is reported only when a semantic model is available.
public class UnusedTypeTests
{
    private static IReadOnlyList<Finding> Run(string text, ISemanticModel? semantic)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []) { Semantic = semantic };
        new UnusedTypeAnalyzer().Analyze(context);

        return context.Findings;
    }

    private sealed class FakeSemanticModel(IEnumerable<(string Document, (int Start, int End) Span)> usages)
        : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) => [];

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) => usages;
    }

    [Fact]
    public void UnusedClass_IsReported_WhenTheModelFindsNoUse()
    {
        var finding = Assert.Single(Run("class Point {\n}\n", new FakeSemanticModel([])));

        Assert.Equal("SOC025", finding.Descriptor.Id);
        Assert.Equal("Point", finding.Data);
    }

    [Fact]
    public void UsedClass_IsNotReported()
    {
        var usage = (Document: @"C:\project\app.scs", Span: (0, 5));

        Assert.Empty(Run("class Point {\n}\n", new FakeSemanticModel([usage])));
    }

    [Fact]
    public void WithoutASemanticModel_NothingIsReported()
    {
        Assert.Empty(Run("class Point {\n}\n", null));
    }

    [Fact]
    public void PublicClass_IsNotReported()
    {
        Assert.Empty(Run("public class Point {\n}\n", new FakeSemanticModel([])));
    }

    [Fact]
    public void UnderscoredClass_IsNotReported()
    {
        Assert.Empty(Run("class _Point {\n}\n", new FakeSemanticModel([])));
    }
}
