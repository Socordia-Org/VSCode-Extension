using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Where a declaration stands comes from the position the parser recorded for it. For a parameter that is the
// parameter's own text - searching the signature instead can stop at another parameter's type.
public class ParameterNavigationTests
{
    private const string Path = @"C:\project\use.scs";

    private const string Source = """
        func f(a: result, result: i32) -> i32 {
            return result;
        }
        """;

    private static LocationOrLocationLinks? DefinitionAt(string needle, int extra)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var unit = parser.Parse(Path, Source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);

        return new DefinitionHandler(buffers, workspace, resolver)
            .Handle(
                new DefinitionParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                    Position = At(needle, extra)
                },
                CancellationToken.None)
            .Result;
    }

    // The position of a needle in the text, moved `extra` characters into it.
    private static Position At(string needle, int extra)
    {
        var index = Source.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var at = index + extra;
        var before = Source[..(at + 1)];
        var line = before.Count(c => c == '\n');

        return new Position(line, at - before.LastIndexOf('\n') - 1);
    }

    // The parameter `result` has the name of the type of the parameter before it. The jump must land on the
    // parameter, not on that type name.
    [Fact]
    public void DefinitionOnAParameterWhoseNameIsAlsoATypeName_JumpsToTheParameter()
    {
        var definition = DefinitionAt("return result", extra: 7);

        var location = Assert.Single(definition!.Select(item => item.Location));

        Assert.Equal(0, location!.Range.Start.Line);
        Assert.Equal(Source.Split('\n')[0].IndexOf("result: i32", StringComparison.Ordinal),
            location.Range.Start.Character);
    }
}
