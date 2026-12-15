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
        CaretContextKind.Value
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

            if (_cache.TryGetValue(path, out var cached))
                return cached;

            var items = FunctionCatalog.FromAssemblies(context.Assemblies, ModuleNames.ImportsOf(context.Buffer))
                .Select(FunctionCatalog.ToCompletionItem)
                .ToList();

            _cache[path] = items;
            return items;
        }
    }
}
