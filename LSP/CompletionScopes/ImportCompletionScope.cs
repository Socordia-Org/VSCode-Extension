using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Suggests the next segment of an import path, from the namespaces of the core libraries and of the project. A star
// follows the path: it imports every namespace below it.
public class ImportCompletionScope : ContextCompletionHandler
{
    public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind>
    {
        CaretContextKind.ImportScope
    };

    public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context)
    {
        var import = context.Matchings.LastOrDefault(node => node is ImportStatement);

        return import is null ? [] : GetItems(import, context.Assemblies);
    }

    public IEnumerable<CompletionItem> GetItems(AstNode node, IReadOnlyList<string> assemblies)
    {
        var path = node is ImportStatement import ? ModuleNames.PathOf(import.Expression) : string.Empty;

        var segments = Utils.SuggestNamespace(path, assemblies);

        // Without a path there is no namespace to put a star behind.
        if (path.Length == 0)
            return segments;

        return [.. segments, Star(path)];
    }

    private static CompletionItem Star(string path) => new()
    {
        Label = "*",
        Kind = CompletionItemKind.Operator,
        Detail = "the namespaces below",
        Documentation = new StringOrMarkupContent(new MarkupContent
        {
            Kind = MarkupKind.Markdown,
            Value = $"```scs\nimport {path}.*;\n```\n\nImports `{path}` and every namespace below it."
        })
    };
}
