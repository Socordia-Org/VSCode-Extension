using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Suggests the mixins an `includes` clause can name, narrowed to the ones that fit the kind of type it belongs to.
public static class MixinCompletion
{
    // True when the caret stands in an `includes` clause, so only mixin names fit there.
    public static bool IsMixinReference(string text, Position position)
    {
        var before = PrefixAt(text, position);

        var index = before.LastIndexOf("includes", StringComparison.Ordinal);
        if (index < 0)
            return false;

        // `myincludes` is an identifier, not the keyword.
        if (index > 0 && TextSearch.IsIdentifierPart(before[index - 1]))
            return false;

        var rest = before[(index + "includes".Length)..];

        // The clause ends at the body, at a semicolon or at the next header keyword; until then a mixin list is
        // written, with arguments such as `Serialize(ignore_fields: true)`.
        return rest.All(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || "_,().:$\"'[]".Contains(c));
    }

    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, IEnumerable<AstNode> enclosing)
    {
        var kind = KindOf(enclosing);
        var items = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);

        foreach (var mixin in units.SelectMany(unit => unit.Declarations.Children.OfType<MixinDeclaration>()))
        {
            if (kind is not null && mixin.TargetKinds.Count > 0 && !mixin.TargetKinds.Contains(kind))
                continue;

            items[mixin.Name] = new CompletionItem
            {
                Label = mixin.Name,
                Kind = CompletionItemKind.Class,
                Detail = mixin.TargetKinds.Count > 0 ? string.Join(", ", mixin.TargetKinds) : "every kind",
                LabelDetails = new CompletionItemLabelDetails { Detail = "mixin" }
            };
        }

        return items.Values.OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    // The kind of type the clause belongs to. `implement X includes …` names its type elsewhere, so nothing is
    // narrowed there.
    private static string? KindOf(IEnumerable<AstNode> enclosing)
    {
        foreach (var node in enclosing)
        {
            switch (node)
            {
                case InterfaceDeclaration:
                    return "interface";
                case StructDeclaration:
                    return "struct";
                case ClassDeclaration:
                    return "class";
                case ImplementationDeclaration:
                    return null;
            }
        }

        return null;
    }

    // The text of the caret's line up to the caret, clamped to what the server knows of the text.
    private static string PrefixAt(string text, Position position)
    {
        var lines = text.Split('\n');
        var index = Math.Clamp(position.Line, 0, lines.Length - 1);
        var line = lines[index].TrimEnd('\r');

        return line[..Math.Clamp(position.Character, 0, line.Length)];
    }
}