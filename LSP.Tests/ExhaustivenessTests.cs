using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC043: a match that leaves values, enum members or union variants uncovered without a catch-all arm.
public class ExhaustivenessTests
{
    private const string Path = @"C:\project\main.scs";

    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        var context = new AnalysisContext(unit, _ => [], units: [unit]);
        new ExhaustivenessAnalyzer().Analyze(context);

        return context.Findings;
    }

    private static IReadOnlyList<Finding> RunWithSemantic(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text.Replace("\r\n", "\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);
        var workspace = new WorkspaceSemanticModel(new Workspace(buffers));
        var context = new AnalysisContext(unit, _ => [], units: [unit]) { Semantic = workspace };
        new ExhaustivenessAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void BoolMatchMissingFalse_IsReported()
    {
        var finding = Assert.Single(Run("""
            public func choose(v: bool) -> i32 {
                match (v) {
                    case true:
                        return 1;
                }
            }
            """));

        Assert.Equal("The match is not exhaustive; missing values: false", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.Values, plan.Kind);
        Assert.Equal(["false"], plan.Cases);
        Assert.Equal("i32", plan.ReturnType);
    }

    [Fact]
    public void BoolMatchWithBothValues_IsExhaustive()
    {
        Assert.Empty(Run("""
            public func choose(v: bool) -> i32 {
                match (v) {
                    case true:
                        return 1;
                    case false:
                        return 0;
                }
            }
            """));
    }

    [Fact]
    public void BoolMatchWithGuardedArm_StillMissesTheValue()
    {
        var finding = Assert.Single(Run("""
            public func choose(v: bool, flag: bool) -> i32 {
                match (v) {
                    case true when flag:
                        return 1;
                    case false:
                        return 0;
                }
            }
            """));

        Assert.Equal("The match is not exhaustive; missing values: true", finding.Message);
    }

    [Fact]
    public void BoolMatchWithDefault_IsExhaustive()
    {
        Assert.Empty(Run("""
            public func choose(v: bool) -> i32 {
                match (v) {
                    case true:
                        return 1;
                    default:
                        return 0;
                }
            }
            """));
    }

    [Fact]
    public void EnumMatchMissingMember_IsReportedAndFixed()
    {
        var text = """
            public enum Color { Red, Green, Blue }
            public func paint(c: Color) -> i32 {
                let r = match c {
                    Color::Red => 1,
                    Color::Green => 2,
                };
                return r;
            }
            """.Replace("\r\n", "\n");
        var finding = Assert.Single(RunWithSemantic(text));

        Assert.Equal("The match is not exhaustive; missing values: Blue", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.Values, plan.Kind);
        Assert.Equal("Color", plan.EnumType);
        Assert.Equal("i32", plan.ResultType);

        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        Assert.Equal("Add missing cases", fix.Title);
        var change = Assert.Single(fix.Changes);
        Assert.Contains("Color::Blue => default(i32),", change.NewText);
    }

    [Fact]
    public void EnumMatchWithAllMembers_IsExhaustive()
    {
        Assert.Empty(RunWithSemantic("""
            public enum Color { Red, Green, Blue }
            public func paint(c: Color) -> i32 {
                let r = match c {
                    Color::Red => 1,
                    Color::Green => 2,
                    Color::Blue => 3,
                };
                return r;
            }
            """));
    }

    [Fact]
    public void UnionMatchMissingVariant_IsReportedAndFixed()
    {
        const string text = """
            public class Circle { let radius: i32; }
            public class Square { let side: i32; }
            public union Shape(Circle, Square);
            public func area(s: Shape) -> i32 {
                match (s) {
                    case Circle c:
                        return c.radius;
                }
            }
            """;
        var finding = Assert.Single(Run(text));

        Assert.Equal("The match is not exhaustive; missing variants: Square", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.Variants, plan.Kind);
        Assert.Equal(["Square"], plan.Cases);

        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);
        Assert.Contains("case Square:", change.NewText);
        Assert.Contains("return default(i32);", change.NewText);
    }

    [Fact]
    public void UnionMatchWithAllVariants_IsExhaustive()
    {
        Assert.Empty(Run("""
            public class Circle { let radius: i32; }
            public class Square { let side: i32; }
            public union Shape(Circle, Square);
            public func area(s: Shape) -> i32 {
                match (s) {
                    case Circle c:
                        return c.radius;
                    case Square q:
                        return q.side;
                }
            }
            """));
    }

    [Fact]
    public void MatchWithoutCoverage_IsReportedAndCatchAllIsAdded()
    {
        const string text = """
            public func compare(a: i32, b: i32) -> i32 {
                match (a) {
                    case 1:
                        return b;
                }
            }
            """;
        var finding = Assert.Single(Run(text));

        Assert.Equal("The match is not exhaustive; add a catch-all case (default or _)", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.CatchAll, plan.Kind);

        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        Assert.Equal("Add catch-all case", fix.Title);
        var change = Assert.Single(fix.Changes);
        Assert.Contains("default:", change.NewText);
        Assert.Contains("return default(i32);", change.NewText);
    }

    [Fact]
    public void MatchWithIrrefutableArm_IsExhaustive()
    {
        Assert.Empty(Run("""
            public func make(a: i32) -> i32 {
                match (a) {
                    case 1:
                        return 2;
                    case _:
                        return 0;
                }
            }
            """));
    }

    [Fact]
    public void MatchWithUnknownSubjectType_IsNotReported()
    {
        Assert.Empty(Run("""
            public func make() -> i32 {
                match (missing) {
                    case 1:
                        return 2;
                }
            }
            """));
    }
}
