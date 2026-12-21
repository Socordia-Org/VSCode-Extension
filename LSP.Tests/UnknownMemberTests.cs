using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC040: a member read from a closed project class must be declared by that class or one of its implement blocks.
public class UnknownMemberTests
{
    private const string Vector = "class Vector\n{\n    let X: i32;\n}\n";

    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new UnknownMemberAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void MissingMemberOfAClosedClass_IsReported()
    {
        var finding = Assert.Single(Run(Vector + "\nfunc use(v: Vector) -> none {\n    let y = v.Y;\n}\n"));

        Assert.Equal("SOC040", finding.Descriptor.Id);
        Assert.Equal("Y", finding.Data);
    }

    [Fact]
    public void DeclaredMember_IsNotReported()
    {
        Assert.Empty(Run(Vector + "\nfunc use(v: Vector) -> none {\n    let x = v.X;\n}\n"));
    }

    // A member an implement block adds to the class is a member of it.
    [Fact]
    public void MemberOfAnImplementBlock_IsNotReported()
    {
        Assert.Empty(Run(Vector + "\nimplement Vector\n{\n    func Length() -> i32\n    {\n        return 0;\n    }\n}\n\nfunc use(v: Vector) -> none {\n    let n = v.Length;\n}\n"));
    }

    // A class with a base type can receive members from outside the project, so its unknown members are not judged.
    [Fact]
    public void ClassWithABaseType_IsNotJudged()
    {
        Assert.Empty(Run("class Animal\n{\n}\n\nclass Dog : Animal\n{\n}\n\nfunc use(d: Dog) -> none {\n    let n = d.Name;\n}\n"));
    }
}
