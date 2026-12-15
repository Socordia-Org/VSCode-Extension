using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// Offers the language snippets that fit at a declaration or statement start.
public sealed class SnippetCompletionScope : ContextCompletionHandler
{
    public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind>
    {
        CaretContextKind.Root,
        CaretContextKind.Statements,
        CaretContextKind.Members
    };

    public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context) =>
        SnippetCompletion.ItemsFor(context.Matchings, context.Text, context.Caret.Offset);
}
