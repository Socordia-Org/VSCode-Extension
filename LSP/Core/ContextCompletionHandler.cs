using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// A completion scope for one set of caret contexts. The manager picks the scopes whose contexts contain the caret's
// kind. The assemblies of the document's project are part of the context, because what fits often depends on the
// libraries, not only on the source.
public abstract class ContextCompletionHandler
{
    public abstract IReadOnlySet<CaretContextKind> Contexts { get; }

    public abstract IEnumerable<CompletionItem> GetItems(CompletionScopeContext context);
}