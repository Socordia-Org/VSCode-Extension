using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

public class UnionCompletionScope : ContextCompletionHandler
{
    public override Type MatchingNodeType => typeof(UnionDeclaration);

    public override IEnumerable<CompletionItem> GetItems(AstNode node)
    {
        yield return new CompletionItem { Label = "let", Kind = CompletionItemKind.Keyword };
    }
}
