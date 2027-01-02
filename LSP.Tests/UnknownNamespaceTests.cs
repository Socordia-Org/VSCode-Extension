using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class UnknownNamespaceTests
{
    [Fact]
    public void UnknownImport_ReportsUnknownNamespace()
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(
            @"C:\project\main.scs",
            "import Geometry.DoesNotExist;\n");
        var context = new AnalysisContext(unit, _ => [], knownNamespaces: () =>
            ["Geometry", "System"]);

        new UnknownNamespaceAnalyzer().Analyze(context);

        var finding = Assert.Single(context.Findings);
        Assert.Equal("SOC004", finding.Descriptor.Id);
        Assert.Equal("Namespace 'Geometry.DoesNotExist' does not exist.", finding.Message);
    }

    [Fact]
    public void KnownImport_IsNotReported()
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(
            @"C:\project\main.scs",
            "import System.Collections;\n");
        var context = new AnalysisContext(unit, _ => [], knownNamespaces: () =>
            ["System", "System.Collections"]);

        new UnknownNamespaceAnalyzer().Analyze(context);

        Assert.Empty(context.Findings);
    }

    [Fact]
    public void IncompleteImport_IsNotReported()
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(
            @"C:\project\main.scs",
            "import Geometry.Does");
        var context = new AnalysisContext(unit, _ => [], knownNamespaces: () => []);

        new UnknownNamespaceAnalyzer().Analyze(context);

        Assert.Empty(context.Findings);
    }

    [Fact]
    public void DottedPrefixWithResolvedDescendant_IsKnown()
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(
            @"C:\project\main.scs",
            "import Geometry;\n");
        var context = new AnalysisContext(unit, _ => [], knownNamespaces: () =>
            ["Geometry.Points"]);

        new UnknownNamespaceAnalyzer().Analyze(context);

        Assert.Empty(context.Findings);
    }
}
