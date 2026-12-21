using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hover and definition on a member that a mixin generated. The member stands nowhere in the text, so both handlers
// follow the tag of the generated node to the declaration it was written as.
public class MixinNavigationTests
{
    private const string UsePath = @"C:\project\use.scs";
    private const string MixinsPath = @"C:\project\mixins.scs";

    private const string ShoutMixin = """
        public mixin Shout {
            implement SELF {
                func Shout() -> string {
                    return "hi";
                }
            }
        }
        """;

    private const string PointWithShout = """
        public struct Point includes Shout {
            let X: i32;
        }

        func call(p: Point) {
            let text = p.Shout();
        }
        """;

    private sealed class Session(BufferManager buffers, Workspace workspace, SymbolResolver resolver)
    {
        public BufferManager Buffers { get; } = buffers;
        public Workspace Workspace { get; } = workspace;
        public SymbolResolver Resolver { get; } = resolver;

        public static Session Open(string useText, string mixinText, params string[] libraries)
        {
            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, path =>
                string.Equals(path, UsePath, StringComparison.OrdinalIgnoreCase) ? libraries : []);

            // Like the editor: a document is registered before the next one is parsed, so the next parse sees it.
            var mixins = parser.Parse(MixinsPath, mixinText);
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(MixinsPath), mixins);

            var use = parser.Parse(UsePath, useText);
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(UsePath), use);

            var workspace = new Workspace(buffers);

            return new Session(buffers, workspace, new SymbolResolver(buffers, workspace));
        }

        public DocumentUri Uri(string path) => DocumentUri.FromFileSystemPath(path);

        public Hover? Hover(string path, string text, string needle, int extra = 0) =>
            new HoverHandler(Buffers, Workspace, Resolver)
                .Handle(new HoverParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = Uri(path) },
                    Position = At(text, needle, extra)
                }, CancellationToken.None)
                .Result;

        public LocationOrLocationLinks? Definition(string path, string text, string needle, int extra = 0) =>
            new DefinitionHandler(Buffers, Workspace, Resolver)
                .Handle(new DefinitionParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = Uri(path) },
                    Position = At(text, needle, extra)
                }, CancellationToken.None)
                .Result;
    }

    // The position of a needle in the text, moved `extra` characters into it.
    private static Position At(string text, string needle, int extra = 0)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var at = index + extra;
        var before = text[..(at + 1)];
        var line = before.Count(c => c == '\n');

        return new Position(line, at - before.LastIndexOf('\n') - 1);
    }

    private static string Text(Hover? hover) => hover?.Contents?.MarkupContent?.Value ?? string.Empty;

    [Fact]
    public void HoverOnAGeneratedMember_NamesTheMixin()
    {
        var session = Session.Open(PointWithShout, ShoutMixin);

        var hover = session.Hover(UsePath, PointWithShout, "p.Shout()", extra: 2);

        Assert.Contains("func Shout(): string", Text(hover), StringComparison.Ordinal);
        Assert.Contains("From mixin `Shout`", Text(hover), StringComparison.Ordinal);
    }

    [Fact]
    public void DefinitionOnAGeneratedMember_JumpsIntoTheMixin()
    {
        var session = Session.Open(PointWithShout, ShoutMixin);

        var definition = session.Definition(UsePath, PointWithShout, "p.Shout()", extra: 2);

        var location = Assert.Single(definition!.Select(item => item.Location));
        Assert.EndsWith("mixins.scs", location!.Uri.ToString(), StringComparison.OrdinalIgnoreCase);

        // The member inside the mixin body, not the declaration of the mixin itself.
        Assert.Equal(2, location.Range.Start.Line);
    }

    [Fact]
    public void DefinitionOnTheNameInIncludes_JumpsToTheMixin()
    {
        var session = Session.Open(PointWithShout, ShoutMixin);

        var definition = session.Definition(UsePath, PointWithShout, "includes Shout", extra: 10);

        var location = Assert.Single(definition!.Select(item => item.Location));
        Assert.EndsWith("mixins.scs", location!.Uri.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, location.Range.Start.Line);
    }

    [Fact]
    public void HoverOnAGeneratedMemberOfALibraryMixin_NamesTheMixin()
    {
        var session = Session.Open(PointWithShout, string.Empty, ShoutMixin);

        var hover = session.Hover(UsePath, PointWithShout, "p.Shout()", extra: 2);

        Assert.Contains("From mixin `Shout`", Text(hover), StringComparison.Ordinal);
    }

    // Without a referenced assembly there is no rendered source to open; Hover still names the mixin. A real library
    // mixin is covered by MixinDefinitionTests.DefinitionOnAGeneratedMemberOfALibraryMixin_OpensTheMixinSource.
    [Fact]
    public void DefinitionOnAGeneratedMemberOfALibraryMixin_WithoutAnAssembly_HasNoTarget()
    {
        var session = Session.Open(PointWithShout, string.Empty, ShoutMixin);

        Assert.Null(session.Definition(UsePath, PointWithShout, "p.Shout()", extra: 2));
    }

    [Fact]
    public void HoverOnTheNameInIncludes_NamesTheMixin()
    {
        var session = Session.Open(PointWithShout, ShoutMixin);

        var hover = session.Hover(UsePath, PointWithShout, "includes Shout", extra: 10);

        Assert.Contains("mixin Shout", Text(hover), StringComparison.Ordinal);
    }
}
