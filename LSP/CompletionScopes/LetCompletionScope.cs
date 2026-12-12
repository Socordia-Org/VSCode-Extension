using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Offers `mut` for a `let` declaration that is not mutable yet.
public class LetCompletionScope : ContextCompletionHandler
{
    public override Type MatchingNodeType => typeof(VariableStatement);

    public override IEnumerable<CompletionItem> GetItems(AstNode node)
    {
        //ToDo: add completion for type

        if (node is VariableStatement { IsMutable: false })
            yield return new CompletionItem { Label = "mut", Kind = CompletionItemKind.Keyword };
    }
}
