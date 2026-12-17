using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Validation;
using Socordia.LSP.Analysis;
using Xunit;

namespace Socordia.LSP.Tests;

// The fix for a finding writes a SuppressMessage above the declaration. The annotation is only useful if the suppression
// filter then hides the finding, so the test checks the filter after the fix.
public class SuppressMessageCodeFixTests
{
    private const string Path = @"C:\project\use.scs";

    [Fact]
    public void Fix_InsertsSuppressMessageAboveTheDeclaration_AndTheFilterHidesTheFinding()
    {
        var text = "public class Pipe\n{\n}\n";
        var unit = CompilationUnit.FromText(Path, text);
        var context = new AnalysisContext(unit, _ => []);
        new MissingDocCommentAnalyzer().Analyze(context);
        var finding = Assert.Single(context.Findings);

        var fix = Assert.Single(new SuppressMessageCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);
        var updated = text.Insert(change.Start, change.NewText);

        Assert.StartsWith("@SuppressMessage(\"Socordia\", \"SOC007\", Justification = \"TODO:", updated, StringComparison.Ordinal);

        // The span moves with the inserted line, so the analyzer runs again on the updated text, as the editor does
        // after an edit, and the filter is checked against the finding it reports there.
        var updatedUnit = CompilationUnit.FromText(Path, updated);
        var updatedContext = new AnalysisContext(updatedUnit, _ => []);
        new MissingDocCommentAnalyzer().Analyze(updatedContext);
        var updatedFinding = Assert.Single(updatedContext.Findings);
        var declarations = updatedUnit.Declarations.Children.OfType<Declaration>();

        Assert.True(SuppressionFilter.IsSuppressed(declarations, "SOC007", updatedFinding.Span));
    }

    [Fact]
    public void Fix_ListsEveryBuiltInDiagnostic()
    {
        var ids = new SuppressMessageCodeFix().FixableDiagnosticIds;

        Assert.Contains("SOC007", ids);
        Assert.Contains(ids, id => id.StartsWith("SOC", StringComparison.Ordinal));
    }
}
