using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The rules added with the quick fixes. Each rule reports the case it is named for and not its neighbours.
public class ExtraRulesTests
{
    private static IReadOnlyList<Finding> Run(IDiagnosticAnalyzer analyzer, string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "main.scs")), text);
        var context = new AnalysisContext(unit, _ => []);
        analyzer.Analyze(context);

        return context.Findings;
    }

    // Runs with one library type known, `IList` from `System.Collections.Generic`, so a missing import can be reported.
    private static IReadOnlyList<Finding> RunWithNamespaces(IDiagnosticAnalyzer analyzer, string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "main.scs")), text);
        var context = new AnalysisContext(unit, name => name == "IList`1" ? ["System.Collections.Generic"] : []);
        analyzer.Analyze(context);

        return context.Findings;
    }

    // Runs with the core libraries' namespaces, so the lookup sees both the generic and the non-generic IEnumerable.
    private static IReadOnlyList<Finding> RunWithCoreNamespaces(IDiagnosticAnalyzer analyzer, string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "main.scs")), text);
        var context = new AnalysisContext(unit, name => Utils.NamespacesDeclaring(name, []));
        analyzer.Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void UnusedParameter_IsReported()
    {
        var findings = Run(new UnusedParameterAnalyzer(), "func Run(x: i32) {\n    return 1;\n}\n");

        Assert.Equal("x", Assert.Single(findings).Data);
    }

    [Fact]
    public void UsedParameter_IsNotReported()
    {
        Assert.Empty(Run(new UnusedParameterAnalyzer(), "func Run(x: i32) {\n    return x;\n}\n"));
    }

    // A parameter with a leading underscore is intentionally unused, so it is not reported.
    [Fact]
    public void UnderscoredParameter_IsNotReported()
    {
        Assert.Empty(Run(new UnusedParameterAnalyzer(), "func Run(_x: i32) {\n    return 1;\n}\n"));
    }

    [Fact]
    public void UnusedParameterFix_PrefixesTheName()
    {
        const string text = "func Run(x: i32) {\n    return 1;\n}\n";
        var finding = Assert.Single(Run(new UnusedParameterAnalyzer(), text));

        var fix = Assert.Single(new UnusedParameterCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);

        Assert.Equal("_", change.NewText);
        Assert.Equal(text.IndexOf('x'), change.Start);
    }

    [Fact]
    public void EmptyIf_IsReported()
    {
        var findings = Run(new EmptyBlockAnalyzer(), "func Run() {\n    if (true) {\n    }\n}\n");

        Assert.Single(findings);
    }

    [Fact]
    public void IfWithAStatement_IsNotReported()
    {
        Assert.Empty(Run(new EmptyBlockAnalyzer(), "func Run() {\n    if (true) {\n        return 1;\n    }\n}\n"));
    }

    [Fact]
    public void EmptyIfFix_RemovesTheStatement()
    {
        const string text = "func Run() {\n    if (true) {\n    }\n    let x: i32 = 1;\n}\n";
        var finding = Assert.Single(Run(new EmptyBlockAnalyzer(), text));

        var fix = Assert.Single(new EmptyBlockCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);
        var updated = text.Remove(change.Start, change.End - change.Start)
            .Insert(change.Start, change.NewText);

        Assert.Equal("func Run() {\n    let x: i32 = 1;\n}\n", updated);
    }

    [Fact]
    public void EmptyBlock_CodeFixIsRegistered()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.FixesFor("SOC010"), fix => fix is EmptyBlockCodeFix);
    }

    [Fact]
    public void ShadowedLocal_IsReported()
    {
        var findings = Run(new ShadowedLocalAnalyzer(), "func Run(x: i32) {\n    let x: i32 = 2;\n    return x;\n}\n");

        Assert.Equal("x", Assert.Single(findings).Data);
    }

    // A magic number is any literal other than 0 and 1; those two are common and carry their meaning.
    [Fact]
    public void MagicNumber_IsReported()
    {
        var findings = Run(new MagicNumberAnalyzer(), "func Run() {\n    return 42;\n}\n");

        Assert.Equal("42", Assert.Single(findings).Data);
    }

    [Fact]
    public void ZeroAndOne_AreNotMagic()
    {
        Assert.Empty(Run(new MagicNumberAnalyzer(), "func Run() {\n    return 0 + 1;\n}\n"));
    }

    [Fact]
    public void TypeNameMatchingTheFile_IsNotReported()
    {
        Assert.Empty(Run(new TypeNameAnalyzer(), "class main { }\n"));
    }

    [Fact]
    public void TypeNameNotMatchingTheFile_IsReported()
    {
        var finding = Assert.Single(Run(new TypeNameAnalyzer(), "class Other { }\n"));

        // The data is the type's name, which the quick fix renames the file to.
        Assert.Equal("Other", finding.Data);
    }

    [Fact]
    public void ModuleNameIsIgnored_OnlyTheTypeCounts()
    {
        Assert.Empty(Run(new TypeNameAnalyzer(), "module Socordia.Base;\nclass main { }\n"));
    }

    // The base library modules are imported implicitly, so an explicit import of one is never reported as unused.
    [Fact]
    public void ExplicitImportOfABaseLibraryModule_IsNotReportedAsUnused()
    {
        var findings = Run(new UnusedImportAnalyzer(),
            "import Socordia.Base.Macros;\nfunc main() { }\n");

        Assert.Empty(findings);
    }

    [Fact]
    public void ExplicitImportOfAnotherModule_IsStillReportedAsUnused()
    {
        var findings = Run(new UnusedImportAnalyzer(),
            "import Other.Module;\nfunc main() { }\n");

        Assert.Single(findings, finding => finding.Data == "Other.Module");
    }

    // A name provided by a base library module is already imported, so it is not reported as missing.
    [Fact]
    public void TypeOfABaseLibraryModule_IsNotReportedAsMissingImport()
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(
            System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "main.scs")),
            "func main(x: BaseThing) { }\n");
        var context = new AnalysisContext(unit, name => name == "BaseThing" ? ["Socordia.Base"] : []);
        new MissingImportAnalyzer().Analyze(context);

        Assert.Empty(context.Findings);
    }

    [Fact]
    public void QualifiedGenericType_IsNotReportedAsMissingImport()
    {
        var findings = RunWithNamespaces(new MissingImportAnalyzer(),
            "tag not_empty<T>(value: System.Collections.Generic.IList<T>) where value.Count > 0;\n");

        Assert.DoesNotContain(findings, finding => finding.Message.Contains("'IList' is not imported"));
    }

    [Fact]
    public void UnqualifiedGenericType_IsReportedAsMissingImport()
    {
        var findings = RunWithNamespaces(new MissingImportAnalyzer(),
            "tag not_empty<T>(value: IList<T>) where value.Count > 0;\n");

        Assert.Contains(findings, finding => finding.Message.Contains("'IList' is not imported"));
    }

    [Fact]
    public void GenericType_SuggestsTheNamespaceOfTheGenericDefinition()
    {
        var findings = RunWithCoreNamespaces(new MissingImportAnalyzer(), "func Run(items: IEnumerable<i32>) { }\n");

        Assert.Equal("System.Collections.Generic", Assert.Single(findings, finding => finding.Message.Contains("'IEnumerable' is not imported")).Data);
    }

    [Fact]
    public void NonGenericType_KeepsTheNamespaceOfTheNonGenericDefinition()
    {
        var findings = RunWithCoreNamespaces(new MissingImportAnalyzer(), "func Run(items: IEnumerable) { }\n");

        Assert.Equal("System.Collections", Assert.Single(findings, finding => finding.Message.Contains("'IEnumerable' is not imported")).Data);
    }

    [Fact]
    public void GenericArity_SelectsOnlyTheDefinitionWithThatArity()
    {
        Assert.Equal(["System.Collections.Generic"], Utils.NamespacesDeclaring("IEnumerable`1", []));
        Assert.Equal(["System.Collections"], Utils.NamespacesDeclaring("IEnumerable", []));
    }

    [Fact]
    public void FileOfTagDeclarationsOnly_IsNotReported()
    {
        Assert.Empty(Run(new TypeNameAnalyzer(),
            "module Socordia.Base;\ntag not_empty(value: string) where value != none;\n"));
    }

    [Fact]
    public void UnusedFunction_IsReported()
    {
        var finding = Assert.Single(Run(new UnusedFunctionAnalyzer(), "func Helper() {\n    return 1;\n}\n"));

        Assert.Equal("Helper", finding.Data);
    }

    [Fact]
    public void CalledFunction_IsNotReported()
    {
        // Helper is called from Run, so only Run - which nothing calls - is reported.
        var finding = Assert.Single(Run(new UnusedFunctionAnalyzer(), "func Helper() {\n    return 1;\n}\nfunc Run() {\n    Helper();\n}\n"));

        Assert.Equal("Run", finding.Data);
    }

    [Fact]
    public void MixedOperatorsFix_WrapsTheExpression()
    {
        const string text = "func Run() {\n    return 1 + 2 * 3;\n}\n";
        var finding = Assert.Single(Run(new MixedOperatorsAnalyzer(), text));

        var fix = Assert.Single(new MixedOperatorsCodeFix().Fix(finding, text));

        Assert.Equal(2, fix.Changes.Count);
        Assert.All(fix.Changes, change => Assert.Contains(change.NewText, new[] { "(", ")" }));
    }

    [Fact]
    public void UnsortedImports_IsReportedOnce_AndTheFixSortsTheRun()
    {
        var text = "import b;\nimport a;\n";
        var finding = Assert.Single(Run(new UnsortedImportsAnalyzer(), text));

        var fix = Assert.Single(new UnsortedImportsCodeFix().Fix(finding, text));
        var change = Assert.Single(fix.Changes);

        Assert.Equal("import a;\nimport b;", change.NewText);
    }

    [Fact]
    public void UnsortedImports_IsSilentWhenSorted()
    {
        Assert.Empty(Run(new UnsortedImportsAnalyzer(), "import a;\nimport b;\n"));
    }

    [Fact]
    public void ExtraBlankLines_AreReportedAndRemovedLeavingOne()
    {
        var text = "let a: i32;\n\n\n\nlet b: i32;\n";
        var finding = Assert.Single(Run(new ExtraBlankLinesAnalyzer(), text));

        var change = Assert.Single(Assert.Single(new ExtraBlankLinesCodeFix().Fix(finding, text)).Changes);
        var result = text.Remove(change.Start, change.End - change.Start);

        Assert.Equal("let a: i32;\n\nlet b: i32;\n", result);
    }

    [Fact]
    public void ExtraBlankLines_ASingleBlankLineIsFine()
    {
        Assert.Empty(Run(new ExtraBlankLinesAnalyzer(), "let a: i32;\n\nlet b: i32;\n"));
    }

    [Fact]
    public void TrailingWhitespace_IsReportedAndRemoved()
    {
        var text = "let a: i32;   \nlet b: i32;\n";
        var finding = Assert.Single(Run(new TrailingWhitespaceAnalyzer(), text));

        var change = Assert.Single(Assert.Single(new TrailingWhitespaceCodeFix().Fix(finding, text)).Changes);
        var result = text.Remove(change.Start, change.End - change.Start);

        Assert.Equal("let a: i32;\nlet b: i32;\n", result);
    }

    [Fact]
    public void TrailingWhitespace_KeepsCarriageReturnsOfCrLfFiles()
    {
        var text = "let a: i32;  \r\nlet b: i32;\r\n";
        var finding = Assert.Single(Run(new TrailingWhitespaceAnalyzer(), text));

        var change = Assert.Single(Assert.Single(new TrailingWhitespaceCodeFix().Fix(finding, text)).Changes);
        var result = text.Remove(change.Start, change.End - change.Start);

        Assert.Equal("let a: i32;\r\nlet b: i32;\r\n", result);
    }
}