using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class ContextCompletionManagerTests
{
    private sealed class FixedScope(CaretContextKind kind, string label, string? detail = null) : ContextCompletionHandler
    {
        public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind> { kind };

        public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context) =>
            [new CompletionItem { Label = label, Detail = detail }];
    }

    private static CompletionScopeContext Context(CaretContextKind kind)
    {
        var unit = CompilationUnit.FromText("func f() -> none { }");
        return new CompletionScopeContext(
            new CaretContext(kind, string.Empty, 0, null), unit, [], unit.Document.Text, []);
    }

    [Fact]
    public void RunsOnlyScopesWhoseContextMatches()
    {
        var manager = new ContextCompletionManager(
            new FixedScope(CaretContextKind.Root, "root"),
            new FixedScope(CaretContextKind.Statements, "statement"));

        Assert.Collection(
            manager.GetItems(Context(CaretContextKind.Root)),
            item => Assert.Equal("root", item.Label));
    }

    [Fact]
    public void DropsDuplicateItemsAcrossScopes()
    {
        var manager = new ContextCompletionManager(
            new FixedScope(CaretContextKind.Root, "same", "detail"),
            new FixedScope(CaretContextKind.Root, "same", "detail"));

        Assert.Single(manager.GetItems(Context(CaretContextKind.Root)));
    }
}
