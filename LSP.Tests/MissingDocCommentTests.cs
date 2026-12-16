using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Analysis;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC007 asks for a documentation comment on a function and on a type. A type is declared once and used everywhere, so
// the rule covers classes, structs, interfaces, enums, unions, mixins and the other ways to declare one.
public class MissingDocCommentTests
{
    private const string Path = @"C:\project\use.scs";

    private static (CompilationUnit Unit, IReadOnlyList<Finding> Findings) Analyze(string text)
    {
        var unit = CompilationUnit.FromText(Path, text.Replace("\r\n", "\n"));
        var context = new AnalysisContext(unit, _ => []);

        new MissingDocCommentAnalyzer().Analyze(context);

        return (unit, context.Findings);
    }

    private static string Messages(string text) =>
        string.Join(" | ", Analyze(text).Findings.Select(finding => finding.Message));

    [Fact]
    public void TypeWithoutDocComment_IsReported()
    {
        var findings = Analyze("""
            public class Pipe
            {
            }
            """).Findings;

        var finding = Assert.Single(findings);
        Assert.Equal("Class 'Pipe' has no documentation comment.", finding.Message);
        Assert.Equal("Pipe", finding.Data);
    }

    [Fact]
    public void TypeWithDocComment_IsNotReported()
    {
        Assert.Empty(Analyze("""
            /// <summary>A pipe.</summary>
            public class Pipe
            {
            }
            """).Findings);
    }

    // Every way to declare a type is covered, with the keyword the message names it by.
    [Theory]
    [InlineData("public struct Point\n{\n    let X: i32;\n}", "Struct 'Point'")]
    [InlineData("public interface Paint\n{\n}", "Interface 'Paint'")]
    [InlineData("public enum Colour\n{\n    Red,\n}", "Enum 'Colour'")]
    [InlineData("public mixin Shout\n{\n}", "Mixin 'Shout'")]
    [InlineData("public union Number\n{\n    Whole: i32;\n}", "Union 'Number'")]
    [InlineData("public bitfield Flags\n{\n    A: 1;\n}", "Bit field 'Flags'")]
    [InlineData("public union Shape(obj, string);", "Union 'Shape'")]
    [InlineData("using Count as i32;", "Type alias 'Count'")]
    public void EveryKindOfType_IsReported(string declaration, string expected)
    {
        Assert.Contains(expected, Messages(declaration), StringComparison.Ordinal);
    }

    // A type and the functions beside it are reported independently; a documented type stays quiet.
    [Fact]
    public void TypeAndFunction_AreReportedIndependently()
    {
        const string text = """
            /// <summary>A pipe.</summary>
            public class Pipe
            {
                let X: i32;
            }

            func Flow() -> i32
            {
                return 1;
            }
            """;

        var messages = Messages(text);

        Assert.Contains("Function 'Flow'", messages, StringComparison.Ordinal);
        Assert.DoesNotContain("Class 'Pipe'", messages, StringComparison.Ordinal);
    }

    // A constructor, a destructor and a finalizer need no documentation: what they do belongs to the type's comment.
    [Fact]
    public void ConstructorDestructorAndFinalizer_AreNotReported()
    {
        const string text = """
            /// <summary>A pipe.</summary>
            public class Pipe
            {
                let X: i32;

                constructor(value: i32)
                {
                    X = value;
                }

                destructor
                {
                }

                finalizer
                {
                }
            }
            """;

        Assert.Empty(Analyze(text).Findings);
    }

    // An operator carries its meaning in the symbol it stands for, so it needs no sentence of its own.
    [Fact]
    public void Operator_IsNotReported()
    {
        const string text = """
            /// <summary>A pipe.</summary>
            public class Pipe
            {
                let X: i32;
            }

            implement Pipe
            {
                operator func add(lhs: Pipe, rhs: Pipe) -> Pipe
                {
                    return lhs;
                }

                operator func equality(lhs: Pipe, rhs: Pipe) -> bool
                {
                    return true;
                }
            }
            """;

        Assert.Empty(Analyze(text).Findings);
    }

    // A unit is a name for a scale, and a base library declares dozens of them: `unit m of f64;` needs no sentence.
    [Fact]
    public void Unit_IsNotReported()
    {
        Assert.Empty(Analyze("""
            unit mm of f64;
            unit m of f64;
            unit km of f64;
            """).Findings);
    }

    // A module initializer is called by the runtime and never by the code around it, so it needs no sentence of its
    // own either.
    [Fact]
    public void ModuleInitializer_IsNotReported()
    {
        const string text = """
            /// <summary>A pipe.</summary>
            public class Pipe
            {
                let X: i32;
            }

            @ModuleInitializer
            func setup()
            {
            }
            """;

        Assert.Empty(Analyze(text).Findings);
    }

    // The fix writes the comment above the annotations, because the parser reads the doc comment before them.
    [Fact]
    public void Fix_AddsTheCommentAboveTheAnnotations()
    {
        const string text = """
            @Obsolete("old")
            public class Pipe
            {
            }
            """;

        var (_, findings) = Analyze(text);
        var finding = Assert.Single(findings);

        var fix = Assert.Single(new AddDocCommentCodeFix().Fix(finding, text.Replace("\r\n", "\n")));
        var change = Assert.Single(fix.Changes);
        var updated = change.NewText;

        Assert.StartsWith("/// <summary>", updated, StringComparison.Ordinal);
        Assert.Contains("TODO: describe Pipe.", updated, StringComparison.Ordinal);
        Assert.Equal(0, change.Start);
    }
}