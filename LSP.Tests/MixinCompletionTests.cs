using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// An `includes` clause offers the mixins of the open documents and of the project's libraries, narrowed to the kind
// of type the clause belongs to. A library mixin is a type marked with MixinAttribute, which is all the editor needs,
// because the expansion removed the declaration's source from the assembly.
public class MixinCompletionTests
{
    private static List<string> Labels(string text, params string[] assemblies)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\use.scs", text.Replace("\r\n", "\n"));

        var enclosing = unit.Declarations.Children.OfType<AstNode>().ToList();

        return [.. MixinCompletion.GetItems([unit], enclosing, assemblies).Select(item => item.Label ?? string.Empty)];
    }

    private static string LibraryAssembly => typeof(Library.Print).Assembly.Location;

    [Fact]
    public void MixinOfALibrary_IsOffered()
    {
        Assert.Contains("Print",
            Labels("class Pipe includes Print\n{\n    let X: i32;\n}\n", LibraryAssembly));
    }

    // The mixin fits interfaces only, so a class that includes something must not be offered it.
    [Fact]
    public void MixinOfALibraryForAnotherKind_IsNotOffered()
    {
        Assert.DoesNotContain("Describe",
            Labels("class Pipe includes Print\n{\n    let X: i32;\n}\n", LibraryAssembly));
    }

    [Fact]
    public void MixinOfTheOpenDocuments_IsStillOffered()
    {
        Assert.Contains("Shout",
            Labels("mixin Shout {\n}\n\nclass Pipe includes Print\n{\n    let X: i32;\n}\n"));
    }

    // The kinds of a library mixin filter the same way: on an interface the one that fits interfaces is offered.
    [Fact]
    public void MixinOfALibraryForInterfaces_IsOfferedOnAnInterface()
    {
        Assert.Contains("Describe",
            Labels("interface Paint includes Print\n{\n}\n", LibraryAssembly));
    }

    // Right after a type's name the mixin is written with the `includes` keyword in front of it.
    [Fact]
    public void AfterTypeName_MixinInsertsTheIncludesKeyword()
    {
        var items = MixinCompletion.GetItems([], [], [LibraryAssembly], "class");

        var print = Assert.Single(items, item => item.Label == "Print");
        Assert.Equal("includes Print", print.InsertText);
    }

    // In an `includes` clause the name is already written, so the item inserts only the mixin's name.
    [Fact]
    public void InsideIncludesClause_MixinInsertsOnlyTheName()
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\use.scs",
            "class Pipe includes Print\n{\n    let X: i32;\n}\n");
        var items = MixinCompletion.GetItems([unit], [], [LibraryAssembly]);

        Assert.All(items, item => Assert.Null(item.InsertText));
    }

    // The header keyword is only offered where a clause can start: not after `includes` has been written, and not
    // while the word typed is the keyword itself.
    [Theory]
    [InlineData("class Pipe ", "class")]
    [InlineData("struct Point ", "struct")]
    [InlineData("interface Paint ", "interface")]
    [InlineData("enum Color ", "enum")]
    [InlineData("union Shape ", "union")]
    [InlineData("class Box<T> ", "class")]
    [InlineData("class Pipe Pr", "class")]
    [InlineData("class Pipe incl", null)]
    [InlineData("class Pipe includes ", null)]
    [InlineData("let x = 1 ", null)]
    public void HeaderKeyword_IsTheDeclarationKeywordOnlyAfterATypeName(string before, string? expected)
    {
        var position = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(0, before.Length);

        Assert.Equal(expected, MixinCompletion.HeaderKeyword(before, position));
    }

    // Enums and unions are mixin targets too, so the kind of the declaration filters them the same way.
    [Fact]
    public void MixinForEnums_IsOfferedOnAnEnum()
    {
        Assert.Contains("Tag",
            Labels("""
                mixin Tag for enum
                {
                }

                enum Color includes Tag
                {
                    Red
                }
                """));
    }

    [Fact]
    public void MixinForUnions_IsOfferedOnAUnion()
    {
        Assert.Contains("Tag",
            Labels("""
                mixin Tag for union
                {
                }

                union Shape(Circle, Square) includes Tag;

                class Circle
                {
                }

                class Square
                {
                }
                """));
    }

    [Fact]
    public void MixinForClasses_IsNotOfferedOnAUnion()
    {
        Assert.DoesNotContain("Tag",
            Labels("""
                mixin Tag for class
                {
                }

                union Shape(Circle, Square) includes Tag;

                class Circle
                {
                }

                class Square
                {
                }
                """));
    }

    // Without the project's libraries only what the documents declare is known, so no library name appears.
    [Fact]
    public void WithoutLibraries_NoLibraryMixinIsOffered()
    {
        Assert.DoesNotContain("Print",
            Labels("class Pipe includes Print\n{\n    let X: i32;\n}\n"));
    }
}
