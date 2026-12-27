using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC044: `==` or `!=` on floating-point operands. The operand types come from the semantic model, so the rule stays
// silent without one.
public class RawFloatEqualityTests
{
    private static IReadOnlyList<Finding> Run(string text, ISemanticModel? semantic)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []) { Semantic = semantic };
        new RawFloatEqualityAnalyzer().Analyze(context);

        return context.Findings;
    }

    // Reports the type of each operand by the text it is written with, which is enough for these tests.
    private sealed class TypedModel(IReadOnlyDictionary<string, string> typeOfText, string source) : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) => [];

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) => [];

        public string? TypeDisplayOf(CompilationUnit unit, AstNode node)
        {
            if (node.Span is not { } span)
                return null;

            var written = source[span.Start..span.End];
            return typeOfText.GetValueOrDefault(written);
        }
    }

    [Fact]
    public void FloatEquality_IsReported()
    {
        const string text = "func same(a: f64, b: f64) -> bool { return a == b; }\n";
        var model = new TypedModel(new Dictionary<string, string> { ["a"] = "f64", ["b"] = "f64" }, text);

        var finding = Assert.Single(Run(text, model));

        Assert.Equal("SOC044", finding.Descriptor.Id);
    }

    [Fact]
    public void FloatInequality_IsReported()
    {
        const string text = "func differ(a: f32, b: f32) -> bool { return a != b; }\n";
        var model = new TypedModel(new Dictionary<string, string> { ["a"] = "f32", ["b"] = "f32" }, text);

        Assert.Single(Run(text, model));
    }

    [Fact]
    public void IntegerEquality_IsNotReported()
    {
        const string text = "func same(a: i32, b: i32) -> bool { return a == b; }\n";
        var model = new TypedModel(new Dictionary<string, string> { ["a"] = "i32", ["b"] = "i32" }, text);

        Assert.Empty(Run(text, model));
    }

    [Fact]
    public void WithoutASemanticModel_NothingIsReported()
    {
        const string text = "func same(a: f64, b: f64) -> bool { return a == b; }\n";

        Assert.Empty(Run(text, null));
    }

    // The quick fix replaces the operator, and only the operator, with `~==`.
    [Fact]
    public void QuickFix_ReplacesEqualityWithTheToleranceOperator()
    {
        const string text = "func same(a: f64, b: f64) -> bool { return a == b; }\n";
        var model = new TypedModel(new Dictionary<string, string> { ["a"] = "f64", ["b"] = "f64" }, text);
        var finding = Assert.Single(Run(text, model));

        var fix = Assert.Single(new RawFloatEqualityCodeFix().Fix(finding, text));

        var change = Assert.Single(fix.Changes);
        Assert.Equal("~==", change.NewText);
        Assert.Equal("==", text[change.Start..change.End]);
    }

    // `!=` has no tolerance counterpart, so no fix is offered for it.
    [Fact]
    public void QuickFix_IsNotOfferedForInequality()
    {
        const string text = "func differ(a: f64, b: f64) -> bool { return a != b; }\n";
        var model = new TypedModel(new Dictionary<string, string> { ["a"] = "f64", ["b"] = "f64" }, text);
        var finding = Assert.Single(Run(text, model));

        Assert.Empty(new RawFloatEqualityCodeFix().Fix(finding, text));
    }
}
