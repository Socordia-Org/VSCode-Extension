using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.Core.CompilerService;
using Socordia.LSP.Core;

namespace Socordia.LSP;

public static class Utils
{
    public static IEnumerable<CompletionItem> SuggestPrimitiveTypenames()
    {
        yield return new CompletionItem { Label = "i8", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u8", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i16", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u16", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i32", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u32", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i64", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u64", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "f16", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "f32", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "f64", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "char", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "string", Kind = CompletionItemKind.TypeParameter };
    }

    // The referenced assemblies do not change while the server runs, so the map is built once, on first use.
    private static readonly Lazy<NamespaceMap> NamespaceIndex = new(() => NamespaceMap.From(
        typeof(int).Assembly,
        typeof(MacroLibAttribute).Assembly,
        typeof(List<>).Assembly));

    // The namespaces of the libraries the server knows about that declare a public type with this simple name.
    public static IEnumerable<string> NamespacesDeclaring(string typeName)
    {
        return KnownAssemblies
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => t.Name == typeName || t.Name.StartsWith(typeName + "`", StringComparison.Ordinal))
            .Select(t => t.Namespace)
            .OfType<string>()
            .Distinct();
    }

    private static readonly System.Reflection.Assembly[] KnownAssemblies =
    [
        typeof(int).Assembly,
        typeof(MacroLibAttribute).Assembly,
        typeof(List<>).Assembly
    ];

    public static IEnumerable<CompletionItem> SuggestNamespace(string requestedName)
    {
        var completions = NamespaceIndex.Value.Resolve(requestedName);

        return completions
            .Select(_ => new CompletionItem { Label = _, Kind = CompletionItemKind.Module });
    }
}