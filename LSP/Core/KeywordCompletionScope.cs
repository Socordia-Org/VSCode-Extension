using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// Offers the keywords that fit at a declaration or statement start.
public sealed class KeywordCompletionScope : ContextCompletionHandler
{
    public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind>
    {
        CaretContextKind.Root,
        CaretContextKind.Statements,
        CaretContextKind.Members
    };

    public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context) =>
        KeywordCompletion.ItemsFor(context.Matchings, context.Text, context.Caret.Offset,
            CompletionSortText.Document);
}
