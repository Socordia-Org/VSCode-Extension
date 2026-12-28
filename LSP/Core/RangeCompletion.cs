using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// The end of a type range in an `implement ... with` clause. A range runs over the integer types only, in the order the
// compiler uses, so only those fit after `..`.
public static class RangeCompletion
{
    private static readonly string[] IntegerTypes = ["i8", "i16", "i32", "i64", "u8", "u16", "u32", "u64"];

    public static IEnumerable<CompletionItem> GetItems() =>
        IntegerTypes.Select(name => new CompletionItem { Label = name, Kind = CompletionItemKind.TypeParameter });
}
