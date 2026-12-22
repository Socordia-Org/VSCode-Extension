using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.Core.CompilerService;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

// Suggests the mixins an `includes` clause can name, narrowed to the ones that fit the kind of type it belongs to.
public static class MixinCompletion
{
    // A type declaration's keyword and name, followed by whitespace and the word typed so far (possibly empty) up to
    // the caret.
    private static readonly Regex HeaderPattern = new(
        @"\b(class|struct|interface|enum|union)\s+[A-Za-z_]\w*(?:<[^<>]*>)?\s+([A-Za-z_]\w*)?$", RegexOptions.Compiled);

    // True when the caret stands in an `includes` clause, so only mixin names fit there.
    public static bool IsMixinReference(string text, Position position)
    {
        var (before, _) = SplitAt(text, position);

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

    // The declaration keyword (`class`, `struct` or `interface`) when the caret stands right after the name of a type
    // declaration, where `includes` may follow. Null when the header already names a clause after the caret, so a
    // second `includes` is not offered.
    public static string? HeaderKeyword(string text, Position position)
    {
        var (before, after) = SplitAt(text, position);

        var match = HeaderPattern.Match(before);
        if (!match.Success || after.Contains("includes", StringComparison.Ordinal))
            return null;

        // A word that is a start of `includes` is the keyword being typed, not a mixin name.
        var typed = match.Groups[2].Value;
        if (typed.Length > 0 && "includes".StartsWith(typed, StringComparison.Ordinal))
            return null;

        return match.Groups[1].Value;
    }

    // The mixins the open documents declare, and those the project's libraries carry a type for. A mixin of the
    // documents wins over one of a library with the same name, because the compiler expands that one. After a type
    // name (`headerKeyword` set) the item also writes the `includes` keyword in front of the mixin.
    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, IEnumerable<AstNode> enclosing,
        IEnumerable<string> assemblies, string? headerKeyword = null, SemanticModel? model = null)
    {
        var kind = headerKeyword ?? KindOf(enclosing);
        var items = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);

        if (model is not null)
        {
            foreach (var mixin in model.GetMixins())
            {
                if (Fits(mixin.Kinds, kind))
                    items[mixin.Name] = ToItem(mixin.Name, mixin.Kinds, mixin.Namespace, headerKeyword is not null);
            }

            return items.Values.OrderBy(item => item.Label, StringComparer.Ordinal);
        }

        foreach (var mixin in units.SelectMany(unit => unit.Declarations.Children.OfType<MixinDeclaration>()))
        {
            var kinds = KindsOf(mixin.TargetKinds);
            if (Fits(kinds, kind))
                items[mixin.Name] = ToItem(mixin.Name, kinds, null, headerKeyword is not null);
        }

        foreach (var mixin in MixinCatalog.FromAssemblies(assemblies))
        {
            if (!items.ContainsKey(mixin.Name) && Fits(mixin.Kinds, kind))
                items[mixin.Name] = ToItem(mixin.Name, mixin.Kinds, mixin.Namespace, headerKeyword is not null);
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

    private static CompletionItem ToItem(string name, MixinKinds kinds, string? ns, bool includeKeyword)
    {
        var value = $"```scs\nclass Type includes {name};\n```";
        if (!string.IsNullOrEmpty(ns))
            value += $"\n\nNamespace: `{ns}`";

        return new CompletionItem
        {
            Label = name,
            InsertText = includeKeyword ? $"includes {name}" : null,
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
                case EnumDeclaration:
                    return "enum";
                case UnionDeclaration:
                    return "union";
                case ImplementationDeclaration:
                    return null;
            }
        }

        return null;
    }

    // The text of the caret's line before and after the caret, clamped to what the server knows of the text.
    private static (string Before, string After) SplitAt(string text, Position position)
    {
        var lines = text.Split('\n');
        var index = Math.Clamp(position.Line, 0, lines.Length - 1);
        var line = lines[index].TrimEnd('\r');
        var caret = Math.Clamp(position.Character, 0, line.Length);

        return (line[..caret], line[caret..]);
    }
}