using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.CompletionScopes;

namespace Socordia.LSP.Core;

// Decides what fits at the caret: namespaces inside an import, otherwise the keywords of the enclosing container.
// Names are added by the caller, because they are not bound to one position.
public class ContextCompletionManager
{
    private readonly ImportCompletionScope _imports = new();

    public IEnumerable<CompletionItem> GetItems(IReadOnlyList<AstNode> matchings, string text, int offset,
        IReadOnlyList<string> assemblies)
    {
        var import = matchings.LastOrDefault(node => node is ImportStatement);

        if (import is not null)
            return _imports.GetItems(import, assemblies);

        return KeywordCompletion.ItemsFor(matchings, text, offset)
            .Concat(SnippetCompletion.ItemsFor(matchings, text, offset));
    }
}