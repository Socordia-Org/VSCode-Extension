using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// Runs the scopes whose declared contexts match the caret. Duplicates are dropped by label and detail, the same way
// the former flat list did across keywords, snippets, names and library functions.
public class ContextCompletionManager(params ContextCompletionHandler[] handlers)
{
    public IEnumerable<CompletionItem> GetItems(CompletionScopeContext context)
    {
        return handlers
            .Where(handler => handler.Contexts.Contains(context.Caret.Kind))
            .SelectMany(handler => handler.GetItems(context))
            .DistinctBy(item => (item.Label, item.Detail));
    }
}