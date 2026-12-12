using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;

namespace Socordia.LSP.Core;

public class ContextCompletionManager
{
    private readonly List<ContextCompletionHandler> _handlers = [];

    public RootCompletionScope RootScope { get; set; }

    public void Add(ContextCompletionHandler handler)
    {
        _handlers.Add(handler);
    }

    // With no node under the cursor the root scope applies. Otherwise the innermost matching scope wins.
    public IEnumerable<CompletionItem> GetItems(IReadOnlyList<AstNode> matchings)
    {
        if (matchings.Count == 0)
            return RootScope.GetItems(null!);

        var items = new List<CompletionItem>();

        foreach (var matchingNode in matchings)
        {
            var scope = GetMatchingScope(matchingNode);

            if (scope is null) continue;

            items = [..scope.GetItems(matchingNode)];
        }

        return items;
    }

    private ContextCompletionHandler? GetMatchingScope(AstNode matchingNode)
    {
        return _handlers.FirstOrDefault(handler => handler.MatchingNodeType.IsInstanceOfType(matchingNode));
    }
}