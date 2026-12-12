using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// A completion scope for one kind of AST node. The manager picks the scope whose node type matches.
public abstract class ContextCompletionHandler
{
    public abstract Type MatchingNodeType { get; }

    public abstract IEnumerable<CompletionItem> GetItems(AstNode node);
}