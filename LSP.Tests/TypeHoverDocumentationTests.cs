using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

public class TypeHoverDocumentationTests
{
    [Fact]
    public void HoverOnAType_ShowsItsDocumentation()
    {
        const string path = @"C:\project\shapes.scs";
        const string text = """
            /// <summary>A point on the plane.</summary>
            class Point { let x: i32; }

            func use(p: Point) -> none { return; }
            """;

        var markup = Markup(Hover(path, text, "Point {"));

        Assert.Contains("A point on the plane.", markup);
    }

    [Fact]
    public void HoverOnATypeUsedInAParameter_ShowsItsDocumentation()
    {
        const string path = @"C:\project\shapes.scs";
        const string text = """
            /// <summary>A point on the plane.</summary>
            class Point { let x: i32; }

            func use(p: Point) -> none { return; }
            """;

        var markup = Markup(Hover(path, text, "Point)"));

        Assert.Contains("A point on the plane.", markup);
    }

    [Fact]
    public void HoverOnATypeUsedAsLocalAndReturnType_ShowsItsDocumentation()
    {
        const string path = @"C:\project\shapes.scs";
        const string text = """
            /// <summary>A point on the plane.</summary>
            class Point { let x: i32; }

            func make() -> Point {
                let p: Point = make();
                return p;
            }
            """;

        var returnType = Markup(Hover(path, text, "Point {"));
        var localType = Markup(Hover(path, text, "Point = make"));

        Assert.Contains("A point on the plane.", returnType);
        Assert.Contains("A point on the plane.", localType);
    }

    // The header of a generic type shows its type parameters, and a default is shown as `V = string`.
    [Fact]
    public void HoverOnAGenericType_ShowsItsTypeParametersWithDefaults()
    {
        const string path = @"C:\project\cache.scs";
        const string text = """
            class Cache<K, V = string> { }

            func use(c: Cache<i32>) -> none { return; }
            """;

        var markup = Markup(Hover(path, text, "Cache<K"));

        Assert.Contains("class Cache<K, V = string>", markup, StringComparison.Ordinal);
    }

    // A generic mixin's header shows its type parameters with their defaults, as a type's does.
    [Fact]
    public void HoverOnAGenericMixin_ShowsItsTypeParametersWithDefaults()
    {
        const string path = @"C:\project\holds.scs";
        const string text = """
            mixin Holds<T, U = string> for class {
                func label() -> U {
                    return "label";
                }
            }
            """;

        var markup = Markup(Hover(path, text, "Holds<T"));

        Assert.Contains("mixin Holds<T, U = string>", markup, StringComparison.Ordinal);
    }

    private static Hover? Hover(string path, string text, string needle)
    {
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);

        return new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(path) },
                Position = At(text, needle)
            }, CancellationToken.None)
            .Result;
    }

    private static string Markup(Hover? hover) => hover?.Contents?.MarkupContent?.Value ?? string.Empty;

    private static Position At(string text, string needle)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..(index + 1)];

        return new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);
    }

    [Fact]
    public void HoverOnATypeDeclaredInAnotherDocument_ShowsItsDocumentation()
    {
        const string declaring = @"C:\project\point.scs";
        const string declaringText = """
            /// <summary>A point on the plane.</summary>
            class Point { let x: i32; }
            """;
        const string usingPath = @"C:\project\use.scs";
        const string usingText = """
            func use(p: Point) -> none { return; }
            """;

        var buffers = new BufferManager();
        var first = new DocumentParser(buffers, _ => []).Parse(declaring, declaringText);
        var second = new DocumentParser(buffers, _ => []).Parse(usingPath, usingText);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(declaring), first);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(usingPath), second);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);
        var hover = new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(usingPath) },
                Position = At(usingText, "Point)")
            }, CancellationToken.None)
            .Result;

        Assert.Contains("A point on the plane.", Markup(hover));
    }
}