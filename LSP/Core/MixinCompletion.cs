using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.Core.CompilerService;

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
        // written, with arguments such as `Serialize(ignore_fields: true)` and type arguments such as `Holds<i32>`.
        return rest.All(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || "_,().:$\"'[]<>".Contains(c));
    }

    // The mixins the open documents declare, and those the project's libraries carry a type for. A mixin of the
    // documents wins over one of a library with the same name, because the compiler expands that one.
    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, IEnumerable<AstNode> enclosing,
        IEnumerable<string> assemblies)
    {
        var kind = KindOf(enclosing);
        var items = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);

        foreach (var mixin in units.SelectMany(unit => unit.Declarations.Children.OfType<MixinDeclaration>()))
        {
            var kinds = KindsOf(mixin.TargetKinds);
            if (Fits(kinds, kind))
                items[mixin.Name] = ToItem(mixin.Name, kinds, null);
        }

        foreach (var mixin in MixinCatalog.FromAssemblies(assemblies))
        {
            if (!items.ContainsKey(mixin.Name) && Fits(mixin.Kinds, kind))
                items[mixin.Name] = ToItem(mixin.Name, mixin.Kinds, mixin.Namespace);
        }

        return items.Values.OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    // A declaration names its kinds as keywords; without a `for` clause it fits every kind.
    private static MixinKinds KindsOf(IReadOnlyList<string> kinds)
    {
        var value = MixinKinds.None;
        foreach (var kind in kinds)
        {
            value |= MixinKindNames.Parse(kind);
        }

        return value;
    }

    private static bool Fits(MixinKinds kinds, string? target) =>
        target is null || kinds is MixinKinds.None or MixinKinds.Any
        || kinds.HasFlag(MixinKindNames.Parse(target));

    private static CompletionItem ToItem(string name, MixinKinds kinds, string? ns)
    {
        var value = $"```scs\nclass Type includes {name};\n```";
        if (!string.IsNullOrEmpty(ns))
            value += $"\n\nNamespace: `{ns}`";

        return new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Class,
            Detail = kinds is MixinKinds.None or MixinKinds.Any
                ? "every kind"
                : string.Join(", ", MixinKindNames.Of(kinds)),
            LabelDetails = new CompletionItemLabelDetails { Detail = "mixin", Description = ns },
            Documentation = new StringOrMarkupContent(new MarkupContent
            {
                Kind = MarkupKind.Markdown,
                Value = value
            })
        };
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