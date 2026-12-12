using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

public class FuncCompletionScope : ContextCompletionHandler
{
    public override Type MatchingNodeType => typeof(FunctionDefinition);

    public override IEnumerable<CompletionItem> GetItems(AstNode node)
    {
        yield return new CompletionItem { Label = "let", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "if", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "else", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "inline", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "while", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "for", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "do", Kind = CompletionItemKind.Keyword };
        yield return new CompletionItem { Label = "print", Kind = CompletionItemKind.Function };
    }
}
