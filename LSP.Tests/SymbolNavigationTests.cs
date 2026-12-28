using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

public class SymbolNavigationTests
{
    private const string Alpha = "alpha";
    private const string Beta = "beta";
    private const string Consumer = "consumer";

    [Fact]
    public async Task RenameReferencesAndLensOnlyUseTheSelectedModule()
    {
        const string declaration = "public func parse(v: i32) -> i32 { return v; }";
        const string call = "func use() -> i32 { return parse(1); }";
        var (buffers, workspace) = Documents(
            (Alpha, $"module Alpha;\n{declaration}\n{call}"),
            (Beta, $"module Beta;\n{declaration}\n{call}"),
            (Consumer, $"module Consumer;\nimport Alpha;\n{call}"));

        var consumer = UriOf(Consumer);
        var alpha = UriOf(Alpha);
        var position = new Position(2, call.IndexOf("parse", StringComparison.Ordinal));
        var document = new TextDocumentIdentifier(consumer);
        var references = await new ReferencesHandler(buffers, workspace).Handle(new ReferenceParams
        {
            TextDocument = document,
            Position = position,
            Context = new ReferenceContext { IncludeDeclaration = true }
        }, CancellationToken.None);
        Assert.NotNull(references);
        Assert.Equal(new[] { (alpha, 1), (alpha, 2), (consumer, 2) },
            references.Select(location => (location.Uri, location.Range.Start.Line)));

        var prepared = await new PrepareRenameHandler(buffers, workspace).Handle(new PrepareRenameParams
        {
            TextDocument = document,
            Position = position
        }, CancellationToken.None);
        Assert.NotNull(prepared);
        Assert.Equal("parse", prepared.PlaceholderRange?.Placeholder);
        Assert.Equal(position, prepared.PlaceholderRange?.Range.Start);

        var edit = await Rename(buffers, workspace, Consumer, position);
        Assert.NotNull(edit?.Changes);
        Assert.Equal(2, edit.Changes.Count);
        Assert.Equal(new[] { 1, 2 }, edit.Changes[alpha].Select(change => change.Range.Start.Line));
        Assert.Single(edit.Changes[consumer]);

        var lensHandler = new CodeLensHandler(buffers, workspace, new UiCulture { Locale = "en" },
            new AnalysisSettings { ReferencesCodeLens = true });
        var lenses = await lensHandler.Handle(new CodeLensParams { TextDocument = new TextDocumentIdentifier(alpha) },
            CancellationToken.None);
        var parseLens = Assert.Single(lenses!, lens => lens.Data?.Value<string>("name") == "parse");
        var resolved = await lensHandler.Handle(parseLens, CancellationToken.None);
        Assert.Equal("2 references", resolved.Command?.Title);
        Assert.Equal(new[] { alpha.ToString(), consumer.ToString() },
            ((JArray)resolved.Command!.Arguments![3]).Select(location => location.Value<string>("uri")));
    }

    [Fact]
    public async Task RenameDoesNotTouchShadowingDeclarationsOrUses()
    {
        const string source = """
            func use(value: i32) -> i32 {
                let before = value;
                if true {
                    let value = 3;
                    let inside = value;
                }
                return value;
            }
            """;
        var (buffers, workspace) = Documents((Alpha, source));

        var outer = await Rename(buffers, workspace, Alpha, new Position(1, 17));
        Assert.Equal(new[] { 0, 1, 6 }, outer!.Changes![UriOf(Alpha)].Select(edit => edit.Range.Start.Line));

        var inner = await Rename(buffers, workspace, Alpha, new Position(4, 22));
        Assert.Equal(new[] { 3, 4 }, inner!.Changes![UriOf(Alpha)].Select(edit => edit.Range.Start.Line));
    }

    [Fact]
    public async Task RenameFindsOnlyTheOverloadWithMatchingArgumentShape()
    {
        const string source = """
            func parse(v: i32) -> i32 { return v; }
            func parse(a: i32, b: i32) -> i32 { return a + b; }
            func use() -> i32 {
                let one = parse(1);
                return parse(1, 2);
            }
            """;
        var (buffers, workspace) = Documents((Alpha, source));

        var edit = await Rename(buffers, workspace, Alpha, new Position(4, 11));
        Assert.Equal(new[] { 1, 4 }, edit!.Changes![UriOf(Alpha)].Select(change => change.Range.Start.Line));
    }

    [Theory]
    [InlineData("import Alpha;\nimport Beta;", "parse")]
    [InlineData("import Alpha;", "unknown")]
    [InlineData("", "parse")]
    public async Task AmbiguousOrUnresolvedUsesCannotStartRenameOrReferences(string imports, string name)
    {
        const string declaration = "public func parse(v: i32) -> i32 { return v; }";
        var call = $"func use() -> i32 {{ return {name}(1); }}";
        var source = $"module Consumer;\n{imports}\n{call}";
        var (buffers, workspace) = Documents(
            (Alpha, $"module Alpha;\n{declaration}"),
            (Beta, $"module Beta;\n{declaration}"),
            (Consumer, source));
        var document = new TextDocumentIdentifier(UriOf(Consumer));
        var position = new Position(source.Count(ch => ch == '\n'), call.IndexOf(name, StringComparison.Ordinal));

        Assert.Null(await Rename(buffers, workspace, Consumer, position));
        Assert.Null(await new PrepareRenameHandler(buffers, workspace).Handle(new PrepareRenameParams
        {
            TextDocument = document,
            Position = position
        }, CancellationToken.None));
        Assert.Null(await new ReferencesHandler(buffers, workspace).Handle(new ReferenceParams
        {
            TextDocument = document,
            Position = position,
            Context = new ReferenceContext { IncludeDeclaration = true }
        }, CancellationToken.None));
    }

    [Fact]
    public async Task RenameRejectsAStaleOriginAndSkipsStaleReferences()
    {
        const string declaration = "func parse() -> i32 { return 0; }";
        const string call = "func use() -> i32 { return parse(); }";
        var (buffers, workspace) = Documents((Alpha, declaration), (Beta, call), (Consumer, call));
        var alpha = UriOf(Alpha);
        var beta = UriOf(Beta);
        var position = new Position(0, 5);
        var prepare = new PrepareRenameParams { TextDocument = new TextDocumentIdentifier(alpha), Position = position };

        buffers.SetText(alpha, "\n" + declaration);
        Assert.Null(await Rename(buffers, workspace, Alpha, position));
        Assert.Null(await new PrepareRenameHandler(buffers, workspace).Handle(prepare, CancellationToken.None));

        buffers.SetText(alpha, declaration);
        buffers.SetText(beta, "\n" + call);
        var edit = await Rename(buffers, workspace, Alpha, position);
        Assert.NotNull(edit?.Changes);
        Assert.DoesNotContain(beta, edit.Changes.Keys);
        Assert.Contains(UriOf(Consumer), edit.Changes.Keys);
    }

    private static Task<WorkspaceEdit?> Rename(BufferManager buffers, Workspace workspace, string file, Position position) =>
        new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(UriOf(file)),
            Position = position,
            NewName = "renamed"
        }, CancellationToken.None);

    private static (BufferManager Buffers, Workspace Workspace) Documents(params (string File, string Source)[] documents)
    {
        var buffers = new BufferManager();
        foreach (var (file, source) in documents)
        {
            var uri = UriOf(file);
            buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(uri.GetFileSystemPath(), source));
        }
        return (buffers, new Workspace(buffers));
    }

    private static DocumentUri UriOf(string file) => DocumentUri.FromFileSystemPath(
        Path.GetFullPath(Path.Combine("unwritten-symbol-test-fixtures", file + ".scs")));
}
