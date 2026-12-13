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
        var path = node is ImportStatement import ? ModuleNames.PathOf(import.Expression) : string.Empty;

        return Utils.SuggestNamespace(path);
    }
}
