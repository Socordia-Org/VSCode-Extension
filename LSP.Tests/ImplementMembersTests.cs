using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Detecting missing interface implementations and base class overrides, and the quick fixes that add them.
public class ImplementMembersTests
{
    private static CompilationUnit Parse(string text)
    {
        var buffers = new BufferManager();
        return new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
    }

    private static IReadOnlyList<Finding> Run(IDiagnosticAnalyzer analyzer, string text,
        ITypeContractProvider? types = null)
    {
        var unit = Parse(text);
        var context = new AnalysisContext(unit, _ => [], units: [unit], types: types);
        analyzer.Analyze(context);
        return context.Findings;
    }

    private static string Apply(string text, CodeFix fix)
    {
        var change = Assert.Single(fix.Changes);
        return text[..change.Start] + change.NewText + text[change.End..];
    }

    [Fact]
    public void MissingInterfaceMember_IsReportedAndFixed()
    {
        const string text = """
            interface IShape
            {
                func Area() -> i32;
            }

            class Square : IShape
            {
                let Size: i32;
            }
            """;

        var finding = Assert.Single(Run(new InterfaceImplementationAnalyzer(), text));
        Assert.Equal(InterfaceImplementationAnalyzer.Descriptor.Id, finding.Descriptor.Id);
        Assert.Contains("Area", finding.Message);

        var fix = Assert.Single(new ImplementInterfaceCodeFix().Fix(finding, text));
        var updated = Apply(text, fix);

        Assert.Contains("func Area() -> i32", updated);
        Assert.Contains("return default(i32);", updated);
        Assert.DoesNotContain("override func Area", updated);
        Assert.Empty(Run(new InterfaceImplementationAnalyzer(), updated));
    }

    [Fact]
    public void ImplementedInterfaceMember_IsNotReported()
    {
        const string text = """
            interface IShape
            {
                func Area() -> i32;
            }

            class Square : IShape
            {
                let Size: i32;
            }

            implement Square
            {
                func Area() -> i32
                {
                    return Size * Size;
                }
            }
            """;

        Assert.Empty(Run(new InterfaceImplementationAnalyzer(), text));
    }

    [Fact]
    public void GenericInterfaceMember_GetsTheTypeArgument()
    {
        const string text = """
            interface IBox<T>
            {
                func Get() -> T;
            }

            class IntBox : IBox<i32>
            {
            }
            """;

        var finding = Assert.Single(Run(new InterfaceImplementationAnalyzer(), text));
        var updated = Apply(text, Assert.Single(new ImplementInterfaceCodeFix().Fix(finding, text)));

        Assert.Contains("func Get() -> i32", updated);
        Assert.Contains("return default(i32);", updated);
    }

    [Fact]
    public void MissingInterfaceMember_GoesIntoAnExistingImplementBlock()
    {
        const string text = """
            interface IShape
            {
                func Area() -> i32;
            }

            class Square : IShape
            {
                let Size: i32;
            }

            implement Square
            {
                constructor(size: i32)
                {
                    Size = size;
                }
            }
            """;

        var finding = Assert.Single(Run(new InterfaceImplementationAnalyzer(), text));
        var updated = Apply(text, Assert.Single(new ImplementInterfaceCodeFix().Fix(finding, text)));

        Assert.Contains("func Area() -> i32", updated);
        var blockStart = updated.IndexOf("implement Square", StringComparison.Ordinal);
        Assert.True(updated.IndexOf("func Area() -> i32", blockStart, StringComparison.Ordinal) > blockStart, updated);
        Assert.Empty(Run(new InterfaceImplementationAnalyzer(), updated));
    }

    [Fact]
    public void SystemInterfaceMember_IsReportedAndFixed()
    {
        const string text = """
            class Resource : System.IDisposable
            {
            }
            """;

        var unit = Parse(text);
        var finding = Assert.Single(Run(new InterfaceImplementationAnalyzer(), text,
            new WorkspaceTypeContracts([unit], [])));
        var updated = Apply(text, Assert.Single(new ImplementInterfaceCodeFix().Fix(finding, text)));

        Assert.Contains("func Dispose()", updated);
    }

    [Fact]
    public void MissingAbstractMember_IsReportedAndOverridden()
    {
        const string text = """
            public abstract class Animal
            {
                public abstract func Sound() -> string;
            }

            class Dog : Animal
            {
            }
            """;

        var finding = Assert.Single(Run(new BaseClassOverrideAnalyzer(), text));
        Assert.Equal(BaseClassOverrideAnalyzer.AbstractDescriptor.Id, finding.Descriptor.Id);
        Assert.Contains("Sound", finding.Message);

        var fix = Assert.Single(new ImplementBaseClassCodeFix().Fix(finding, text));
        var updated = Apply(text, fix);

        Assert.Contains("override func Sound() -> string", updated);
        Assert.Contains("return default(string);", updated);
        Assert.Empty(Run(new BaseClassOverrideAnalyzer(), updated));
    }

    [Fact]
    public void MissingVirtualMember_IsOfferedAsOverride()
    {
        const string text = """
            public class Base
            {
                public virtual func Name() -> string
                {
                    return "base";
                }
            }

            class Derived : Base
            {
            }
            """;

        var finding = Assert.Single(Run(new BaseClassOverrideAnalyzer(), text));
        Assert.Equal(BaseClassOverrideAnalyzer.VirtualDescriptor.Id, finding.Descriptor.Id);

        var updated = Apply(text, Assert.Single(new ImplementBaseClassCodeFix().Fix(finding, text)));

        Assert.Contains("override func Name() -> string", updated);
        Assert.Empty(Run(new BaseClassOverrideAnalyzer(), updated));
    }

    [Fact]
    public void PlainBaseMember_IsNotReported()
    {
        const string text = """
            public class Base
            {
                public func Plain() -> i32
                {
                    return 1;
                }
            }

            class Derived : Base
            {
            }
            """;

        Assert.Empty(Run(new BaseClassOverrideAnalyzer(), text));
        Assert.Empty(Run(new InterfaceImplementationAnalyzer(), text));
    }
}
