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
}