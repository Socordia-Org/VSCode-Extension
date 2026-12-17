using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC026: a property that no document of the project uses. It is reported only when a semantic model is available.
public class UnusedPropertyTests
{
    private const string Property = "class Box {\n    prop Size: i32 {\n        get { return 1; }\n    }\n}\n";

    private static IReadOnlyList<Finding> Run(string text, ISemanticModel? semantic)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []) { Semantic = semantic };
        new UnusedPropertyAnalyzer().Analyze(context);

        return context.Findings;
    }

    private sealed class FakeSemanticModel(IEnumerable<(string Document, (int Start, int End) Span)> usages)
        : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) => [];

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) => usages;
    }

    [Fact]
    public void UnusedProperty_IsReported_WhenTheModelFindsNoUse()
    {
        var finding = Assert.Single(Run(Property, new FakeSemanticModel([])));

        Assert.Equal("SOC026", finding.Descriptor.Id);
        Assert.Equal("Size", finding.Data);
    }

    [Fact]
    public void UsedProperty_IsNotReported()
    {
        var usage = (Document: @"C:\project\app.scs", Span: (0, 4));

        Assert.Empty(Run(Property, new FakeSemanticModel([usage])));
    }

    [Fact]
    public void WithoutASemanticModel_NothingIsReported()
    {
        Assert.Empty(Run(Property, null));
    }

    [Fact]
    public void PublicProperty_IsNotReported()
    {
        const string text = "class Box {\n    public prop Size: i32 {\n        get { return 1; }\n    }\n}\n";

        Assert.Empty(Run(text, new FakeSemanticModel([])));
    }
}
