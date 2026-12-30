using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.Semantics;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Handlers;

// Completion inside a query. After `in` only the sequences that are in scope fit, because a query reads a sequence. A
// clause keyword fits at the start of a clause, so the keywords of the query are offered there.
public static class QueryCompletion
{
    private static readonly string[] Clauses = ["let", "from", "join", "where", "distinct", "orderby", "skip", "take", "group", "select", "aggregate", "chunk", "reverse", "collect", "any", "all", "contains"];

    // The sequences in scope, as the source of the query. The semantic model decides which types are sequences.
    public static IEnumerable<CompletionItem> SourceItems(SemanticModel model, int offset) =>
        model.GetSymbolsInScope(offset)
            .Where(symbol => model.IsSequenceType(symbol.Type))
            .Select(symbol => new CompletionItem
            {
                Label = symbol.Name,
                Kind = CompletionItemKind.Variable,
                Detail = symbol.Type?.Display
            });

    // The keywords a query takes after its source and its clauses.
    public static IEnumerable<CompletionItem> ClauseItems() =>
        Clauses.Select(keyword => new CompletionItem
        {
            Label = keyword,
            Kind = CompletionItemKind.Keyword
        });

    // The names of the collections collect can end with. Each is a plain name, not a snippet, so the editor inserts only
    // the word.
    private static readonly string[] Collections = ["list", "array", "mut array", "set", "dict"];

    public static IEnumerable<CompletionItem> CollectionItems() =>
        Collections.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Keyword,
            InsertText = name,
            InsertTextFormat = InsertTextFormat.PlainText
        });
}