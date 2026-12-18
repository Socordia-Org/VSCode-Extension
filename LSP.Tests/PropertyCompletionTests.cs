using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Properties are offered among the members of an instance and among the static members of a type.
public class PropertyCompletionTests
{
    private static CompilationUnit Parse(string text, out BufferManager buffers)
    {
        buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"props_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);
        return unit;
    }

    [Fact]
    public void MemberCompletion_OffersAPropertyOfTheReceiverType()
    {
        const string text = """
            public class Box
            {
                prop Size: i32 { get { return 1; } }
            }

            func read(box: Box)
            {
            }
            """;

        var unit = Parse(text, out _);
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();

        var items = MemberCompletion.GetItems("box", [function], [unit], unit, text.Length).ToList();

        var property = Assert.Single(items, item => item.Label == "Size");
        Assert.Equal(CompletionItemKind.Property, property.Kind);
        Assert.Equal("i32", property.Detail);
    }

    [Fact]
    public void MemberCompletion_OffersAPropertyAddedByAnImplementBlock()
    {
        const string text = """
            public class Box
            {
            }

            implement Box
            {
                prop Size: i32 { get { return 1; } }
            }

            func read(box: Box)
            {
            }
            """;

        var unit = Parse(text, out _);
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();

        var items = MemberCompletion.GetItems("box", [function], [unit], unit, text.Length).ToList();

        var property = Assert.Single(items, item => item.Label == "Size");
        Assert.Equal(CompletionItemKind.Property, property.Kind);
        Assert.Equal("i32", property.Detail);
    }

    [Fact]
    public void MemberCompletion_OffersAPropertyThroughSelfInsideTheType()
    {
        const string text = """
            public class Box
            {
                let value: i32;
                prop Size: i32 { get { return self.value; } }

                func read()
                {
                }
            }
            """;

        var unit = Parse(text, out _);
        var type = unit.Declarations.Children.OfType<ClassDeclaration>().Single();
        var function = type.Children.OfType<FunctionDefinition>().Single();

        var items = MemberCompletion.GetItems("self", [function, type], [unit], unit, text.Length).ToList();

        var property = Assert.Single(items, item => item.Label == "Size");
        Assert.Equal(CompletionItemKind.Property, property.Kind);
        Assert.Equal("i32", property.Detail);
    }

    [Fact]
    public void StaticMemberCompletion_OffersAStaticProperty()
    {
        const string text = """
            public class Hub
            {
                static prop Count: i32 { get { return 1; } }
                static let Name: string;
                static func Reset() { }
            }
            """;

        var unit = Parse(text, out _);

        var items = StaticMemberCompletion.GetItems([unit], unit, "Hub").ToList();

        var property = Assert.Single(items, item => item.Label == "Count");
        Assert.Equal(CompletionItemKind.Property, property.Kind);
        Assert.Equal("i32", property.Detail);
    }

    [Fact]
    public void StaticMemberCompletion_OffersAStaticPropertyOfAStaticClass()
    {
        const string text = """
            public static class Hub
            {
                prop Count: i32 { get { return 1; } }
            }
            """;

        var unit = Parse(text, out _);

        var items = StaticMemberCompletion.GetItems([unit], unit, "Hub").ToList();

        var property = Assert.Single(items, item => item.Label == "Count");
        Assert.Equal(CompletionItemKind.Property, property.Kind);
        Assert.Equal("i32", property.Detail);
    }
}
