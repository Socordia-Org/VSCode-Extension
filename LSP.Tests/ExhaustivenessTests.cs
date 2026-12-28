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

    private static IReadOnlyList<Finding> RunWithTypes(string text, params string[] assemblies)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text.Replace("\r\n", "\n"));
        var types = new WorkspaceTypeContracts([unit], assemblies);
        var context = new AnalysisContext(unit, _ => [], units: [unit], types: types);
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
    public void DisjunctionFix_AddsMissingArmsAfterGuardedArmWithoutTrailingComma()
    {
        var text = """
            func choose(v: (i32 | string) | bool, flag: bool) -> i32 {
                return match v {
                    i32 => 1,
                    string when flag => 2 // keep this comment
                };
            }
            """.Replace("\r\n", "\n");
        var finding = Assert.Single(RunWithSemantic(text));
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(["string", "bool"], plan.Cases);
        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        Assert.Equal("Add missing cases", fix.Title);

        var updated = Apply(text, fix);
        Assert.Contains("string when flag => 2, // keep this comment", updated);
        Assert.Contains("string => default(i32),", updated);
        Assert.Contains("bool => default(i32),", updated);
        Assert.Empty(RunWithSemantic(updated));
        Assert.Empty(new DocumentParser(new BufferManager(), _ => []).Parse(Path, updated).Messages);
    }

    [Fact]
    public void DisjunctionFix_UsesTheResultAnnotationWhenArmsDoNotRevealIt()
    {
        const string text = "func choose(v: i32 | string) -> i32 { return match v { i32 n => n }; }";
        var finding = Assert.Single(RunWithSemantic(text));
        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        var updated = Apply(text, fix);

        Assert.Contains("i32 n => n,", updated);
        Assert.Contains("string => default(i32),", updated);
        Assert.Empty(RunWithSemantic(updated));
    }

    [Fact]
    public void DisjunctionStatementFix_AddsOnlyTheMissingCase()
    {
        var text = """
            func choose(v: i32 | string) -> i32 {
                match (v) {
                    case string: return 1;
                }
            }
            """.Replace("\r\n", "\n");
        var finding = Assert.Single(Run(text));
        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        var updated = Apply(text, fix);

        Assert.Contains("case i32:", updated);
        Assert.DoesNotContain("default:", updated);
        Assert.Empty(Run(updated));
    }

    private static string Apply(string text, CodeFix fix)
    {
        foreach (var change in fix.Changes.OrderByDescending(change => change.Start))
            text = text[..change.Start] + change.NewText + text[change.End..];
        return text;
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

    [Fact]
    public void ReferencedEnumMatchMissingMember_IsReportedAndFixed()
    {
        var text = """
            public func paint(d: DayOfWeek) -> i32 {
                let r = match d {
                    DayOfWeek::Monday => 1,
                    DayOfWeek::Tuesday => 2,
                    DayOfWeek::Wednesday => 3,
                    DayOfWeek::Thursday => 4,
                    DayOfWeek::Friday => 5,
                    DayOfWeek::Saturday => 6,
                };
                return r;
            }
            """.Replace("\r\n", "\n");
        var finding = Assert.Single(RunWithTypes(text, typeof(DayOfWeek).Assembly.Location));

        Assert.Equal("The match is not exhaustive; missing values: Sunday", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.Values, plan.Kind);
        Assert.Equal(["Sunday"], plan.Cases);
        Assert.Equal("DayOfWeek", plan.EnumType);

        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);
        Assert.Contains("DayOfWeek::Sunday => default(i32),", change.NewText);
    }

    [Fact]
    public void ReferencedEnumMatchWithAllMembers_IsExhaustive()
    {
        Assert.Empty(RunWithTypes("""
            public func paint(d: DayOfWeek) -> i32 {
                let r = match d {
                    DayOfWeek::Monday => 1,
                    DayOfWeek::Tuesday => 2,
                    DayOfWeek::Wednesday => 3,
                    DayOfWeek::Thursday => 4,
                    DayOfWeek::Friday => 5,
                    DayOfWeek::Saturday => 6,
                    DayOfWeek::Sunday => 7,
                };
                return r;
            }
            """, typeof(DayOfWeek).Assembly.Location));
    }

    [Fact]
    public void ReferencedUnionMatchMissingVariant_IsReportedAndFixed()
    {
        var text = """
            public func area(s: RefShape) -> i32 {
                match (s) {
                    case RefCircle c:
                        return 1;
                }
            }
            """.Replace("\r\n", "\n");
        var finding = Assert.Single(RunWithTypes(text, typeof(RefShape).Assembly.Location));

        Assert.Equal("The match is not exhaustive; missing variants: RefSquare", finding.Message);
        var plan = Assert.IsType<ExhaustivenessMissingCases>(finding.Payload);
        Assert.Equal(ExhaustivenessMissingKind.Variants, plan.Kind);
        Assert.Equal(["RefSquare"], plan.Cases);

        var fix = Assert.Single(new ExhaustivenessCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);
        Assert.Contains("case RefSquare:", change.NewText);
        Assert.Contains("return default(i32);", change.NewText);
    }

    [Fact]
    public void ReferencedUnionMatchWithAllVariants_IsExhaustive()
    {
        Assert.Empty(RunWithTypes("""
            public func area(s: RefShape) -> i32 {
                match (s) {
                    case RefCircle c:
                        return 1;
                    case RefSquare:
                        return 2;
                }
            }
            """, typeof(RefShape).Assembly.Location));
    }
}

[System.Runtime.CompilerServices.Union]
public struct RefShape
{
    public RefShape(RefCircle value) { Value = value; }

    public RefShape(RefSquare value) { Value = value; }

    public object? Value { get; }
}

public sealed class RefCircle;

public sealed class RefSquare;
