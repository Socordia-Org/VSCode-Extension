using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC039: a private member is only reachable from its own class and implement blocks.
public class PrivateMemberAccessTests
{
    private const string Vector = "class Vector\n{\n    private let Secret: i32;\n    let Public: i32;\n}\n";

    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new PrivateMemberAccessAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void PrivateFieldUsedFromOutside_IsReported()
    {
        var finding = Assert.Single(Run(Vector + "\nfunc use(v: Vector) -> none {\n    let x = v.Secret;\n}\n"));

        Assert.Equal("SOC039", finding.Descriptor.Id);
        Assert.Equal("Secret", finding.Data);
    }

    [Fact]
    public void PublicFieldUsedFromOutside_IsNotReported()
    {
        Assert.Empty(Run(Vector + "\nfunc use(v: Vector) -> none {\n    let x = v.Public;\n}\n"));
    }

    [Fact]
    public void PrivateFieldInsideItsImplementBlock_IsNotReported()
    {
        Assert.Empty(Run(Vector + "\nimplement Vector\n{\n    func Peek(v: Vector) -> i32\n    {\n        return v.Secret;\n    }\n}\n"));
    }
}
