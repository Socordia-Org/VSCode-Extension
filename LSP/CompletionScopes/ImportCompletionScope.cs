using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Suggests the next segment of an import path, from the namespaces the referenced assemblies provide.
public class ImportCompletionScope : ContextCompletionHandler
{
    public override Type MatchingNodeType => typeof(ImportStatement);

    public override IEnumerable<CompletionItem> GetItems(AstNode node)
    {
        var path = node is ImportStatement import ? PathOf(import.Expression) : string.Empty;

        return Utils.SuggestNamespace(path);
    }

    // The import path is a chain of identifiers separated by dots, as the parser stores it.
    private static string PathOf(AstNode expression)
    {
        return expression is Identifier identifier ? identifier.Name : expression.ToString() ?? string.Empty;
    }
}
