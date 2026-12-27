using Socordia.LSP.Configuration;
using Socordia.Formatting;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The formatter re-indents by brace depth and keeps exactly one space between the name of a declaration and its
// opening brace, so `class Point{` reads like `class Point {`.
public class DocumentFormattingTests
{
    [Fact]
    public void Declaration_KeepsOneSpaceBeforeTheBrace()
    {
        Assert.Equal("public class Point {", DocumentFormattingHandler.Format("public class Point{"));
    }

    [Fact]
    public void Declaration_CollapsesSpacesBeforeTheBrace()
    {
        Assert.Equal("public class Point {", DocumentFormattingHandler.Format("public class Point   {"));
    }

    // By default each step of a pipeline sits on a line of its own, and the steps after the first sit under the value.
    [Fact]
    public void Pipeline_ByDefault_PutsEachStepOnItsOwnLine()
    {
        Assert.Equal(
            "let result = input\n    |> trim()\n    |> parse(10)\n    |> format();",
            DocumentFormattingHandler.Format("let result = input |> trim() |> parse(10) |> format();"));
    }

    [Fact]
    public void Pipeline_InlineStyle_KeepsTheChainOnOneLine()
    {
        var options = new EditorFormattingOptions { PipeStyle = PipeStyle.Inline };

        Assert.Equal("let result = input |> trim() |> parse(10) |> format();",
            DocumentFormattingHandler.Format("let result = input |> trim() |> parse(10) |> format();", options));
    }

    // `and` and `or` are the same operators as `&&` and `||`, so they are spaced and read a sign the same way.
    [Theory]
    [InlineData("let x = a and(b);", "let x = a and ( b );")]
    [InlineData("let x = a&&(b);", "let x = a && ( b );")]
    [InlineData("let x = a or-b;", "let x = a or -b;")]
    [InlineData("let x = a||-b;", "let x = a || -b;")]
    public void WordAndSymbolOperators_FormatTheSameWay(string input, string expected)
    {
        var options = new EditorFormattingOptions { SpaceAroundOperators = true, SpaceInsideParens = SpacingMode.Insert };

        Assert.Equal(expected, DocumentFormattingHandler.Format(input, options));
    }

    // `**`, `<<` and `>>` are one operator each, so they stay together and are spaced like the other binary operators.
    [Theory]
    [InlineData("let x = side**2;", "let x = side ** 2;")]
    [InlineData("let x = 1<<4;", "let x = 1 << 4;")]
    [InlineData("let x = value>>8;", "let x = value>>8;")]
    [InlineData("let x = 2**-1;", "let x = 2 ** -1;")]
    public void ShiftAndPowerOperators_StayTogether(string input, string expected)
    {
        var options = new EditorFormattingOptions { SpaceAroundOperators = true };

        Assert.Equal(expected, DocumentFormattingHandler.Format(input, options));
    }

    // A pipe inside the arguments of a call is part of that call, so it is not split off its line.
    [Fact]
    public void Pipeline_InsideBrackets_IsNotSplit()
    {
        Assert.Equal("let result = wrap(input |> trim());",
            DocumentFormattingHandler.Format("let result = wrap(input |> trim());"));
    }

    // A type that includes mixins ends with the last mixin name, which still belongs to the declaration.
    [Fact]
    public void DeclarationWithIncludes_KeepsOneSpaceBeforeTheBrace()
    {
        Assert.Equal("public struct Point includes Deconstruct {",
            DocumentFormattingHandler.Format("public struct Point includes Deconstruct{"));
    }

    [Theory]
    [InlineData("public mixin Shout{", "public mixin Shout {")]
    [InlineData("public interface Paint{", "public interface Paint {")]
    [InlineData("public enum Colour{", "public enum Colour {")]
    [InlineData("implement SELF{", "implement SELF {")]
    public void EveryKindOfDeclaration_KeepsOneSpaceBeforeTheBrace(string source, string expected)
    {
        Assert.Equal(expected, DocumentFormattingHandler.Format(source));
    }

    // A statement is not a declaration, so its spacing stays as it was written.
    [Fact]
    public void Statement_IsLeftAsItIs()
    {
        Assert.Equal("if(x){", DocumentFormattingHandler.Format("if(x){"));
    }

    // The body of a declaration is indented below it, as before.
    [Fact]
    public void Body_IsIndented()
    {
        var formatted = DocumentFormattingHandler.Format("public class Point{\nlet X: i32;\n}");

        Assert.Equal("public class Point {\n    let X: i32;\n}", formatted);
    }

    [Fact]
    public void EditorConfig_TabIndent_UsesTabs()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string> { ["indent_style"] = "tab" });

        Assert.Equal("public class Point {\n\tlet X: i32;\n}",
            DocumentFormattingHandler.Format("public class Point{\nlet X: i32;\n}", options));
    }

    [Fact]
    public void EditorConfig_IndentSize_SetsTheWidth()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>
        {
            ["indent_style"] = "space",
            ["indent_size"] = "2"
        });

        Assert.Equal("public class Point {\n  let X: i32;\n}",
            DocumentFormattingHandler.Format("public class Point{\nlet X: i32;\n}", options));
    }

    [Fact]
    public void EditorConfig_TrimTrailingWhitespaceFalse_KeepsIt()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>
        {
            ["trim_trailing_whitespace"] = "false"
        });

        Assert.Equal("let X: i32;   ", DocumentFormattingHandler.Format("let X: i32;   ", options));
    }

    [Fact]
    public void EditorConfig_CrlfAndFinalNewline_AreApplied()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>
        {
            ["end_of_line"] = "crlf",
            ["insert_final_newline"] = "true"
        });

        Assert.Equal("let X: i32;\r\nlet Y: i32;\r\n",
            DocumentFormattingHandler.Format("let X: i32;\nlet Y: i32;", options));
    }

    private static EditorFormattingOptions BraceStyle(string value) =>
        EditorFormattingOptions.Default with { NewLineBeforeOpenBrace = EditorFormattingOptions.ParseBraceLines(value) };

    // The Allman style: the brace of a type goes on the line below its name, at the same indentation.
    [Fact]
    public void BraceOnNewLine_ForTypes_SplitsTheBrace()
    {
        Assert.Equal("public class Point\n{\n    let X: i32;\n}",
            DocumentFormattingHandler.Format("public class Point {\nlet X: i32;\n}", BraceStyle("types")));
    }

    [Fact]
    public void BraceOnNewLine_ForFunctions_SplitsTheBrace()
    {
        Assert.Equal("public func Run()\n{\n    return 1;\n}",
            DocumentFormattingHandler.Format("public func Run() {\nreturn 1;\n}", BraceStyle("functions")));
    }

    [Fact]
    public void BraceOnNewLine_ForControlBlocks_SplitsTheBrace()
    {
        Assert.Equal("if (x)\n{\n    y();\n}",
            DocumentFormattingHandler.Format("if (x) {\ny();\n}", BraceStyle("control_blocks")));
    }

    // A category that is not listed keeps its brace on the header, so `class` opens as usual while `if` moves.
    [Fact]
    public void BraceOnNewLine_OnlyListedCategories_AreSplit()
    {
        Assert.Equal("public class Point {\n    if (x)\n    {\n        y();\n    }\n}",
            DocumentFormattingHandler.Format("public class Point {\nif (x) {\ny();\n}\n}", BraceStyle("control_blocks")));
    }

    // A brace on its own line joins the header above it, unless that header's category is meant to keep it apart.
    [Fact]
    public void LoneBrace_IsJoinedToItsHeader_WhenNotListed()
    {
        Assert.Equal("public class Point {\n    let X: i32;\n}",
            DocumentFormattingHandler.Format("public class Point\n{\nlet X: i32;\n}", BraceStyle("functions")));
    }

    [Fact]
    public void LoneBrace_StaysOnItsLine_WhenListed()
    {
        Assert.Equal("public class Point\n{\n    let X: i32;\n}",
            DocumentFormattingHandler.Format("public class Point\n{\nlet X: i32;\n}", BraceStyle("types")));
    }

    [Fact]
    public void BraceOnNewLine_NestedBlocks_KeepTheirDepth()
    {
        Assert.Equal("public class Point\n{\n    func Run()\n    {\n        return 1;\n    }\n}",
            DocumentFormattingHandler.Format("public class Point {\nfunc Run() {\nreturn 1;\n}\n}", BraceStyle("all")));
    }

    [Theory]
    [InlineData("none", BraceLines.None)]
    [InlineData("all", BraceLines.All)]
    [InlineData("types, control_blocks", BraceLines.Types | BraceLines.ControlBlocks)]
    [InlineData("FUNCTIONS, unknown", BraceLines.Functions)]
    [InlineData("nonsense", BraceLines.None)]
    public void BraceSetting_IsParsed(string value, BraceLines expected)
    {
        Assert.Equal(expected, EditorFormattingOptions.ParseBraceLines(value));
    }

    private static EditorFormattingOptions OperatorSpacing() =>
        EditorFormattingOptions.Default with { SpaceAroundOperators = true };

    [Fact]
    public void SpaceAroundOperators_SpacesBinaryOperators()
    {
        Assert.Equal("let x = 1 + 3 * 4;", DocumentFormattingHandler.Format("let x = 1+3*4;", OperatorSpacing()));
    }

    // A sign is not a binary operator, so `-1` and `x = -1` keep the minus attached to the number.
    [Fact]
    public void SpaceAroundOperators_KeepsUnarySignAttached()
    {
        Assert.Equal("let x = -1 + 2;", DocumentFormattingHandler.Format("let x = -1+2;", OperatorSpacing()));
    }

    [Fact]
    public void SpaceAroundOperators_LeavesStringsAndCommentsAlone()
    {
        Assert.Equal("let s = \"1+2\" + 3; // 4+5",
            DocumentFormattingHandler.Format("let s = \"1+2\"+3; // 4+5", OperatorSpacing()));
    }

    [Fact]
    public void SpaceAroundOperators_SpacesComparisons()
    {
        Assert.Equal("if (a >= 1 && b == 2) {", DocumentFormattingHandler.Format("if (a>=1&&b==2) {", OperatorSpacing()));
    }

    // Off by default, so an .editorconfig-free file is formatted as before.
    [Fact]
    public void SpaceAroundOperators_IsOffByDefault()
    {
        Assert.Equal("let x = 1+3*4;", DocumentFormattingHandler.Format("let x = 1+3*4;"));
    }

    [Fact]
    public void SpaceAroundOperators_IsReadFromTheEditorConfig()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>
        {
            [EditorFormattingOptions.OperatorSpaceKey] = "true"
        });

        Assert.True(options.SpaceAroundOperators);
    }

    [Fact]
    public void MaxEmptyLines_CapsARunOfBlankLines()
    {
        var options = EditorFormattingOptions.Default with { MaxEmptyLines = 1 };

        Assert.Equal("let X: i32;\n\nlet Y: i32;", DocumentFormattingHandler.Format("let X: i32;\n\n\n\nlet Y: i32;", options));
    }

    [Fact]
    public void SpaceAfterComma_Insert_AddsASpace()
    {
        var options = EditorFormattingOptions.Default with { SpaceAfterComma = SpacingMode.Insert };

        Assert.Equal("f(a, b, c);", DocumentFormattingHandler.Format("f(a,b,c);", options));
    }

    [Fact]
    public void SpaceAfterComma_Remove_DropsTheSpace()
    {
        var options = EditorFormattingOptions.Default with { SpaceAfterComma = SpacingMode.Remove };

        Assert.Equal("f(a,b,c);", DocumentFormattingHandler.Format("f(a, b, c);", options));
    }

    [Fact]
    public void SpaceInsideParens_Insert_PadsNonEmptyParens()
    {
        var options = EditorFormattingOptions.Default with { SpaceInsideParens = SpacingMode.Insert };

        Assert.Equal("f( a ) + g();", DocumentFormattingHandler.Format("f(a) + g();", options));
    }

    [Fact]
    public void SpaceAfterKeyword_Insert_SpacesTheParen()
    {
        var options = EditorFormattingOptions.Default with { SpaceAfterKeyword = SpacingMode.Insert };

        Assert.Equal("if (x) {", DocumentFormattingHandler.Format("if(x) {", options));
    }

    [Fact]
    public void SpaceBeforeCallParen_Remove_JoinsTheCall()
    {
        var options = EditorFormattingOptions.Default with { SpaceBeforeCallParen = SpacingMode.Remove };

        Assert.Equal("Run(x);", DocumentFormattingHandler.Format("Run (x);", options));
    }

    [Fact]
    public void CollapseSpaces_ReducesRunsToOneSpace()
    {
        var options = EditorFormattingOptions.Default with { CollapseSpaces = true };

        Assert.Equal("let x = 1;", DocumentFormattingHandler.Format("let  x  =  1;", options));
    }

    [Fact]
    public void BlankLineBetweenDeclarations_AddsOneBeforeEachTypeOrFunction()
    {
        var options = EditorFormattingOptions.Default with { BlankLineBetweenDeclarations = true };

        Assert.Equal("public class A {\n}\n\npublic class B {\n}",
            DocumentFormattingHandler.Format("public class A {\n}\npublic class B {\n}", options));
    }

    [Fact]
    public void BlankLineAfterBlockHeader_RemovesTheBlankLineAfterTheOpeningBrace()
    {
        var options = EditorFormattingOptions.Default with { BlankLineAfterBlockHeader = true };

        Assert.Equal("public class A {\n    let X: i32;\n}",
            DocumentFormattingHandler.Format("public class A {\n\n    let X: i32;\n}", options));
    }

    [Fact]
    public void SingleLineBlocks_Expand_SplitsTheBody()
    {
        var options = EditorFormattingOptions.Default with { SingleLineBlocks = SingleLineBlockMode.Expand };

        Assert.Equal("func Run() {\n    return 1;\n}",
            DocumentFormattingHandler.Format("func Run() { return 1; }", options));
    }

    [Fact]
    public void SingleLineBlocks_Collapse_JoinsTheBody()
    {
        var options = EditorFormattingOptions.Default with { SingleLineBlocks = SingleLineBlockMode.Collapse };

        Assert.Equal("func Run() { return 1; }",
            DocumentFormattingHandler.Format("func Run() {\nreturn 1;\n}", options));
    }

    [Fact]
    public void IndentCaseLabels_On_IndentsTheLabelInsideTheMatch()
    {
        var options = EditorFormattingOptions.Default with { IndentCaseLabels = true };

        Assert.Equal("match x {\n    case 1:\n        y();\n}",
            DocumentFormattingHandler.Format("match x {\ncase 1:\ny();\n}", options));
    }

    [Fact]
    public void IndentCaseLabels_Off_KeepsTheLabelAtTheBodyLevel()
    {
        Assert.Equal("match x {\ncase 1:\n    y();\n}",
            DocumentFormattingHandler.Format("match x {\n    case 1:\n        y();\n}"));
    }

    [Fact]
    public void MatchExpression_SpacesAroundArms()
    {
        var options = EditorFormattingOptions.Default with { SpaceAroundOperators = true };

        Assert.Equal("let r = match v {\n    0 => 10,\n    1..10 => 20,\n    _ => 30,\n};",
            DocumentFormattingHandler.Format("let r = match v {\n0=>10,\n1..10=>20,\n_=>30,\n};", options));
    }

    [Fact]
    public void IsPattern_SpacesAroundIs()
    {
        var options = EditorFormattingOptions.Default with { SpaceAroundOperators = true };

        Assert.Equal("let ok = value is Circle c;",
            DocumentFormattingHandler.Format("let ok=value  is  Circle c;", options));
    }

    [Fact]
    public void SpaceAroundColon_Insert_PadsTheAttribute()
    {
        var options = EditorFormattingOptions.Default with { SpaceAroundColon = SpacingMode.Insert };

        Assert.Equal("let X : i32;", DocumentFormattingHandler.Format("let X: i32;", options));
    }

    [Fact]
    public void SpaceAroundColon_Remove_JoinsTheAttribute()
    {
        var options = EditorFormattingOptions.Default with { SpaceAroundColon = SpacingMode.Remove };

        Assert.Equal("let X:i32;", DocumentFormattingHandler.Format("let X : i32;", options));
    }

    [Fact]
    public void MaxLineLength_BreaksAfterACommaInsideParens()
    {
        var options = EditorFormattingOptions.Default with { MaxLineLength = 20 };

        Assert.Equal("f(alpha, beta,\n    gamma);", DocumentFormattingHandler.Format("f(alpha, beta, gamma);", options));
    }

    [Fact]
    public void AlignAssignments_PadsTheNamesToOneColumn()
    {
        var options = EditorFormattingOptions.Default with { AlignAssignments = true };

        Assert.Equal("let a    = 1;\nlet bbbb = 2;", DocumentFormattingHandler.Format("let a = 1;\nlet bbbb = 2;", options));
    }

    [Fact]
    public void SortImportsOnSave_SortsARunOfImports()
    {
        var options = EditorFormattingOptions.Default with { SortImportsOnSave = true };

        Assert.Equal("import Alpha;\nimport Beta;\nlet x = 1;",
            DocumentFormattingHandler.Format("import Beta;\nimport Alpha;\nlet x = 1;", options));
    }

    // `where` clauses of a declaration always stand indented on their own lines, one clause per line. With the brace on
    // its own line the declaration opens below them.
    [Fact]
    public void WhereClauses_StandOnIndentedLines()
    {
        var formatted = DocumentFormattingHandler.Format(
            "public class Box<T> where T : class where U : new()\n{\nlet Value: T;\n}", BraceStyle("types"));

        Assert.Equal(
            "public class Box<T>\n    where T : class\n    where U : new()\n{\n    let Value: T;\n}",
            formatted);
    }

    [Fact]
    public void WhereClause_OnMixinAndFunction_SitsUnderTheHeader()
    {
        Assert.Equal(
            "public mixin Tagged<T> for class\n    where T : IMarker {",
            DocumentFormattingHandler.Format("public mixin Tagged<T> for class where T : IMarker {"));

        Assert.Equal(
            "func Check<T>(value: T) -> T\n    where T : class {",
            DocumentFormattingHandler.Format("func Check<T>(value: T) -> T where T : class {"));
    }

    [Fact]
    public void WhereClause_NestedInAType_IndentsOneLevelDeeperThanTheHeader()
    {
        var formatted = DocumentFormattingHandler.Format(
            "public class Outer {\nfunc Check<T>(value: T) -> T where T : class {\nreturn value;\n}\n}");

        Assert.Equal(
            "public class Outer {\n    func Check<T>(value: T) -> T\n        where T : class {\n        return value;\n    }\n}",
            formatted);
    }

    [Fact]
    public void WhereClause_AlreadyOnItsOwnLine_KeepsItsLine()
    {
        var formatted = DocumentFormattingHandler.Format(
            "class Box<T>\nwhere T : class\n{\nlet Value: T;\n}", BraceStyle("types"));

        Assert.Equal("class Box<T>\n    where T : class\n{\n    let Value: T;\n}", formatted);
    }

    // The formatter may change spacing, but a change of the tokens themselves would change the code. The check passes
    // spacing-only changes and rejects a changed string or a dropped token.
    [Fact]
    public void PreservesTokens_AcceptsSpacingOnly()
    {
        Assert.True(DocumentFormattingHandler.PreservesTokens("let x=1+3;", "let x = 1 + 3;"));
    }

    [Fact]
    public void PreservesTokens_RejectsAChangedString()
    {
        Assert.False(DocumentFormattingHandler.PreservesTokens("let s = \"a b\";", "let s = \"a  b\";"));
    }

    [Fact]
    public void PreservesTokens_RejectsADroppedToken()
    {
        Assert.False(DocumentFormattingHandler.PreservesTokens("f(a, b);", "f(a, );"));
    }

    // Without an .editorconfig the output is the same as before the options existed.
    [Fact]
    public void NoEditorConfig_KeepsTheBuiltInStyle()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>());

        Assert.Equal(EditorFormattingOptions.Default, options);
    }
}