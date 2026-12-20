using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The right side of `|>` is an ordinary call, so hover and definition work there as they do anywhere else.
public class PipelineNavigationTests
{
    private const string Path = @"C:\project\pipe.scs";

    private const string FreeCall = """
        func trim(s: string) -> string { return s; }

        func run(input: string) -> string {
            return input |> trim();
        }
        """;

    private const string MethodCall = """
        class Adder { let offset: i32; }

        implement Adder {
            func add(n: i32) -> i32 { return n + offset; }
        }

        func run(a: Adder) -> i32 {
            return 1 |> a.add();
        }
        """;

    [Fact]
    public void HoverOnAFreeFunctionRightOfPipe_ShowsTheSignature()
    {
        var markup = Markup(Hover(FreeCall, "trim()"));

        Assert.Contains("trim(s: string)", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void DefinitionOnAFreeFunctionRightOfPipe_JumpsToTheFunction()
    {
        var location = Assert.Single(Definition(FreeCall, "trim()").Select(item => item.Location));

        Assert.Equal(0, location!.Range.Start.Line);
        Assert.Equal(FreeCall.Split('\n')[0].IndexOf("trim", StringComparison.Ordinal),
            location.Range.Start.Character);
    }

    [Fact]
    public void HoverOnAMethodRightOfPipe_ShowsTheSignature()
    {
        var markup = Markup(Hover(MethodCall, "add()"));

        Assert.Contains("add(n: i32)", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void DefinitionOnAMethodRightOfPipe_JumpsToTheMethod()
    {
        var location = Assert.Single(Definition(MethodCall, "add()").Select(item => item.Location));

        Assert.Equal(3, location!.Range.Start.Line);
        Assert.Equal(MethodCall.Split('\n')[3].IndexOf("add", StringComparison.Ordinal),
            location.Range.Start.Character);
    }

    private static Hover? Hover(string text, string needle)
    {
        var (buffers, workspace, resolver) = Setup(text);

        return new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                Position = At(text, needle)
            }, CancellationToken.None)
            .Result;
    }

    private static LocationOrLocationLinks Definition(string text, string needle)
    {
        var (buffers, workspace, resolver) = Setup(text);

        return new DefinitionHandler(buffers, workspace, resolver)
            .Handle(new DefinitionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                Position = At(text, needle)
            }, CancellationToken.None)
            .Result!;
    }

    private static (BufferManager Buffers, Workspace Workspace, SymbolResolver Resolver) Setup(string text)
    {
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);

        return (buffers, workspace, resolver);
    }

    private static string Markup(Hover? hover) => hover?.Contents?.MarkupContent?.Value ?? string.Empty;

    private static Position At(string text, string needle)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..(index + 1)];

        return new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);
    }
}
