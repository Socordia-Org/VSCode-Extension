using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Socordia.Semantics.Symbols;
using Xunit;

namespace Socordia.LSP.Tests;

public class StrictOverloadNavigationTests
{
    private const string Alpha = "alpha";
    private const string Beta = "beta";
    private const string Consumer = "consumer";

    [Fact]
    public async Task RenameAndReferences_DistinguishSameArityOverloadsByArgumentType()
    {
        const string source = """
            func parse(v: i32) -> i32 { return v; }
            func parse(v: string) -> i32 { return 0; }
            func use() {
                let a = parse(1);
                let b = parse("hi");
            }
            """;
        var (buffers, workspace) = Documents((Alpha, source));
        var alpha = UriOf(Alpha);
        var document = new TextDocumentIdentifier(alpha);

        var intRefs = await new ReferencesHandler(buffers, workspace).Handle(new ReferenceParams
        {
            TextDocument = document,
            Position = new Position(3, source.Split('\n')[3].IndexOf("parse", StringComparison.Ordinal)),
            Context = new ReferenceContext { IncludeDeclaration = true }
        }, CancellationToken.None);

        Assert.NotNull(intRefs);
        Assert.Equal([0, 3], intRefs!.Select(location => location.Range.Start.Line));

        var strEdit = await Rename(buffers, workspace, Alpha,
            new Position(4, source.Split('\n')[4].IndexOf("parse", StringComparison.Ordinal)));

        Assert.NotNull(strEdit?.Changes);
        Assert.Equal([1, 4], strEdit!.Changes![alpha].Select(change => change.Range.Start.Line));
    }

    [Fact]
    public async Task RenameAndReferences_RejectNotApplicableSameArityCall()
    {
        const string source = """
            func parse(v: i32) -> i32 { return v; }
            func parse(v: string) -> i32 { return 0; }
            func use() {
                let bad = parse(true);
            }
            """;
        var (buffers, workspace) = Documents((Alpha, source));
        var alpha = UriOf(Alpha);
        var position = new Position(3, source.Split('\n')[3].IndexOf("parse", StringComparison.Ordinal));
        var document = new TextDocumentIdentifier(alpha);

        Assert.Null(await new PrepareRenameHandler(buffers, workspace).Handle(new PrepareRenameParams
        {
            TextDocument = document,
            Position = position
        }, CancellationToken.None));
        Assert.Null(await Rename(buffers, workspace, Alpha, position));
        Assert.Null(await new ReferencesHandler(buffers, workspace).Handle(new ReferenceParams
        {
            TextDocument = document,
            Position = position,
            Context = new ReferenceContext { IncludeDeclaration = true }
        }, CancellationToken.None));
    }

    [Fact]
    public async Task ImportedSameArityOverload_IsTargetedWhenLocalOverloadDoesNotMatchType()
    {
        const string alphaSource = """
            module Alpha;
            public func parse(v: i32) -> i32 { return v; }
            public func parse(v: string) -> i32 { return 0; }
            """;
        const string consumerSource = """
            module Consumer;
            import Alpha;
            func parse(v: i32) -> i32 { return v; }
            func use() {
                let a = parse(1);
                let b = parse("hi");
            }
            """;
        var (buffers, workspace) = Documents((Alpha, alphaSource), (Consumer, consumerSource));
        var alpha = UriOf(Alpha);
        var consumer = UriOf(Consumer);

        var strPos = new Position(5, consumerSource.Split('\n')[5].IndexOf("parse", StringComparison.Ordinal));
        var refs = await new ReferencesHandler(buffers, workspace).Handle(new ReferenceParams
        {
            TextDocument = new TextDocumentIdentifier(consumer),
            Position = strPos,
            Context = new ReferenceContext { IncludeDeclaration = true }
        }, CancellationToken.None);

        Assert.NotNull(refs);
        Assert.Equal([(alpha, 2), (consumer, 5)],
            refs!.Select(location => (location.Uri, location.Range.Start.Line)));
    }

    [Fact]
    public async Task AmbiguousOverloadAcrossImportedModules_ProducesNoEditAndPreservesCandidates()
    {
        const string alphaSource = "module Alpha;\npublic func parse(v: i32) -> i32 { return v; }\n";
        const string betaSource = "module Beta;\npublic func parse(v: i32) -> i32 { return v; }\n";
        const string consumerSource = """
            module Consumer;
            import Alpha;
            import Beta;
            func use() -> i32 {
                return parse(1);
            }
            """;
        var (buffers, workspace) = Documents((Alpha, alphaSource), (Beta, betaSource), (Consumer, consumerSource));
        var consumer = UriOf(Consumer);
        var pos = new Position(4, consumerSource.Split('\n')[4].IndexOf("parse", StringComparison.Ordinal));

        Assert.Null(await Rename(buffers, workspace, Consumer, pos));

        var unit = buffers.GetBuffer(consumer)!;
        var model = workspace.Semantics.ModelFor(unit);
        var call = Assert.Single(AstTraversal.Descendants(unit.Declarations).OfType<CallExpression>());
        var info = model.GetSymbolInfo(call);

        Assert.Equal(BindingResult.Ambiguous, info.Result);
        Assert.Null(info.Symbol);
        Assert.Equal(2, info.Candidates.Count);
    }

    [Fact]
    public void SignatureOverloads_StillPreserveAllCandidatesWhenCallIsNotApplicable()
    {
        const string source = """
            func parse(v: i32) -> i32 { return v; }
            func parse(v: string) -> i32 { return 0; }
            func use() {
                let bad = parse(true);
            }
            """;
        var (buffers, workspace) = Documents((Alpha, source));
        var unit = buffers.GetBuffer(UriOf(Alpha))!;

        var signatures = SemanticOverloads.ForCall(buffers, workspace, unit, [], 0, "parse", null, null);
        Assert.Equal(2, signatures.Count);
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
            buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => [])
                .Parse(uri.GetFileSystemPath(), source.Replace("\r\n", "\n")));
        }

        return (buffers, new Workspace(buffers));
    }

    private static DocumentUri UriOf(string file) => DocumentUri.FromFileSystemPath(
        Path.GetFullPath(Path.Combine("unwritten-strict-overload-fixtures", file + ".scs")));
}
