using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The extension methods of a type of another assembly are the functions of the implement blocks on it. They are
// offered among the members of a receiver of that type, although the type itself is not declared in the document.
public class ExtensionMemberCompletionTests
{
    [Fact]
    public void MemberCompletion_OffersMemberGeneratedByLibraryMixinTemplate()
    {
        const string text = """
            class Pipe includes Print
            {
            }

            func use(pipe: Pipe)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"library_mixin_member_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single(candidate =>
            candidate.Signature.Name.Name == "use");
        var assembly = typeof(Library.Print).Assembly.Location;
        var items = MemberCompletion.GetItems("pipe", [function], [unit], unit, text.Length, [assembly])
            .ToList();

        Assert.Contains(items, item => item.Label == "Print" && item.Kind == CompletionItemKind.Method);
    }

    [Fact]
    public void MemberCompletion_OffersGeneratedMixinMember()
    {
        const string text = """
            public mixin Shout {
                implement SELF {
                    func Shout() -> string { return "hi"; }
                }
            }

            public struct Point includes Shout {
                let X: i32;
            }

            func use(point: Point)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"mixin_member_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single(candidate =>
            candidate.Signature.Name.Name == "use");
        var items = MemberCompletion.GetItems("point", [function], [unit], unit, text.Length).ToList();

        Assert.Contains(items, item => item.Label == "Shout" && item.Kind == CompletionItemKind.Method);
    }
    [Fact]
    public void MemberCompletion_OffersAnExtensionMethodOfAForeignType()
    {
        const string text = """
            import System;
            import System.Text;

            implement System.Text.StringBuilder
            {
                func Shout() -> string
                {
                    return self.ToString();
                }
            }

            func use(builder: StringBuilder)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"extension_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        // The receiver is the parameter `builder`, whose type is found through the function that declares it.
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("builder", [function], [unit], unit, text.Length).ToList();

        var shout = Assert.Single(items, item => item.Label == "Shout");
        Assert.Equal(CompletionItemKind.Method, shout.Kind);

        // As in C#, an extension member is shown with the `(extension)` marker.
        Assert.StartsWith("(extension) ", shout.Detail, StringComparison.Ordinal);
    }

    // An enum has no methods of its own, but what an implement block adds to it is offered after a value of the enum.
    [Fact]
    public void MemberCompletion_OffersTheMembersAnImplementBlockAddsToAnEnum()
    {
        const string text = """
            enum Color { Red, Green }

            implement Color
            {
                func Next() -> Color
                {
                    return Color::Green;
                }

                prop IsRed: bool
                {
                    get { return self == Color::Red; }
                }
            }

            func use(color: Color)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"enum_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single(f => f.Signature.Name.Name == "use");
        var items = MemberCompletion.GetItems("color", [function], [unit], unit, text.Length).ToList();

        Assert.Equal(CompletionItemKind.Method, Assert.Single(items, item => item.Label == "Next").Kind);
        Assert.Equal(CompletionItemKind.Property, Assert.Single(items, item => item.Label == "IsRed").Kind);
    }

    // A referenced library type offers its instance methods and properties after the dot, not only extension members.
    [Fact]
    public void LibraryType_OffersItsInstanceMethodsAndProperties()
    {
        const string text = """
            import System.Text;

            func use(builder: StringBuilder)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"library_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var assembly = typeof(System.Text.StringBuilder).Assembly.Location;
        var labels = MemberCompletion.GetItems("builder", [function], [unit], unit, text.Length, [assembly])
            .ToList();

        var length = Assert.Single(labels, item => item.Label == "Length");
        Assert.Equal(CompletionItemKind.Property, length.Kind);
        Assert.Contains(labels, item => item.Label == "Append" && item.Kind == CompletionItemKind.Method);
    }

    // A private member is offered only where the caret is in the type's own code, which is an implement block of it.
    [Fact]
    public void MemberCompletion_HidesAPrivateMemberOutsideItsImplementBlock()
    {
        const string text = """
            class Vector
            {
                private let Secret: i32;
                let Public: i32;
            }

            func use(v: Vector)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"private_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var labels = MemberCompletion.GetItems("v", [function], [unit], unit, text.Length)
            .Select(item => item.Label).ToList();

        Assert.Contains("Public", labels);
        Assert.DoesNotContain("Secret", labels);
    }

    [Fact]
    public void MemberCompletion_OffersAPrivateMemberInsideItsImplementBlock()
    {
        const string text = """
            class Vector
            {
                private let Secret: i32;
            }

            implement Vector
            {
                func Peek() -> i32
                {
                    return self.Secret;
                }
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"private_in_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var implement = unit.Declarations.Children.OfType<ImplementationDeclaration>().Single();
        var peek = implement.Members.OfType<FunctionDefinition>().Single();
        var offset = text.IndexOf("self.Secret", StringComparison.Ordinal);
        var labels = MemberCompletion.GetItems("self", [implement, peek], [unit], unit, offset)
            .Select(item => item.Label).ToList();

        Assert.Contains("Secret", labels);
    }

    // An operator function is offered by its symbol, which is what is written and inserted: `add` reads as `+`.
    [Fact]
    public void MemberCompletion_OffersAnOperatorFunctionBySymbol()
    {
        const string text = """
            class Vector
            {
                operator func add(left: Vector, right: Vector) -> Vector
                {
                    return left;
                }

                func Length() -> i32
                {
                    return 0;
                }
            }

            func use(v: Vector)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"operator_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("v", [function], [unit], unit, text.Length).ToList();

        var plus = Assert.Single(items, item => item.Label == "+");
        Assert.Equal("+", plus.InsertText);
        Assert.DoesNotContain(items, item => item.Label == "add");

        // A function that is no operator keeps its name.
        Assert.Contains(items, item => item.Label == "Length" && item.InsertText is null);
    }
}
