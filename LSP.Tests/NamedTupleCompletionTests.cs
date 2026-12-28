using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A named tuple offers its elements by name, each with the type of the element it names.
public class NamedTupleCompletionTests
{
    private static CompilationUnit Parse(string text, out BufferManager buffers)
    {
        buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ntc_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);
        return unit;
    }

    [Fact]
    public void NamedTuple_OffersItsElementsByName()
    {
        const string text = """
            func read(point: (x: i32, y: bool))
            {
            }
            """;

        var unit = Parse(text, out _);
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();

        var items = MemberCompletion.GetItems("point", [function], [unit], unit, text.Length).ToList();

        var x = Assert.Single(items, item => item.Label == "x");
        Assert.Equal(CompletionItemKind.Field, x.Kind);
        Assert.Equal("i32", x.Detail);

        var y = Assert.Single(items, item => item.Label == "y");
        Assert.Equal("bool", y.Detail);
    }
}
