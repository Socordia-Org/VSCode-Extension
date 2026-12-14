using Socordia.LSP.Configuration;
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

    private static EditorFormattingOptions BraceStyle(string value) => new(
        "    ", true, "\n", false, EditorFormattingOptions.ParseBraceLines(value));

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

    private static EditorFormattingOptions OperatorSpacing() => new(
        "    ", true, "\n", false, BraceLines.None, SpaceAroundOperators: true);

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

    // Without an .editorconfig the output is the same as before the options existed.
    [Fact]
    public void NoEditorConfig_KeepsTheBuiltInStyle()
    {
        var options = EditorFormattingOptions.From(new Dictionary<string, string>());

        Assert.Equal(EditorFormattingOptions.Default, options);
    }
}