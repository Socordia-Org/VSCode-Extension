using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// Offers the free functions that the referenced assemblies carry for the document's imported modules.
public sealed class LibraryFunctionScope : ContextCompletionHandler
{
    private readonly object _lock = new();
    private long _version = -1;
    private readonly Dictionary<string, IReadOnlyList<CompletionItem>> _cache = new(StringComparer.Ordinal);

    public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind>
    {
        CaretContextKind.Root,
        CaretContextKind.Statements,
        CaretContextKind.Members,
        CaretContextKind.Value,
        CaretContextKind.SpreadSource
    };

    public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context)
    {
        var path = context.Buffer.Document.Name;

        lock (_lock)
        {
            if (_version != context.Version)
            {
                _version = context.Version;
                _cache.Clear();
            }

            IReadOnlyList<CompletionItem> items;
            if (!_cache.TryGetValue(path, out items!))
            {
                var signatures = context.Model is { } model
                    ? FunctionCatalog.FromSymbols(model.GetLibraryFunctions(
                        ModuleNames.NamespacesOf(context.Buffer, context.Assemblies)))
                    : FunctionCatalog.FromAssemblies(context.Assemblies, ModuleNames.ImportsOf(context.Buffer))
                        .Concat(PrintAlias.All());

                items = signatures
                    .Select(FunctionCatalog.ToCompletionItem)
                    .ToList();

                _cache[path] = items;
            }

            if (context.Caret.Kind != CaretContextKind.SpreadSource)
                return items;

            var expected = context.Caret.ExpectedSequenceElementType;
            return items
                .Where(item => SpreadCompletion.IsSpreadSourceItem(item, expected))
                .ToList();
        }
    }
}
