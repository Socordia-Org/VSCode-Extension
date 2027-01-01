using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Completion for the configuration of a `Mapper`: its attributes, and the member paths, converters and mappers their
// strings name. Read from the text, so it works while an attribute is still being written.
internal static class MapperCompletion
{
    private static readonly Regex Argument = new(
        """@(?<attribute>Map|IgnoreSource|Ignore|Constant|Default|Uses)\(\s*(?<previous>"(?:[^"\\\r\n]|\\.)*"\s*,\s*)*"(?<typed>[^"\r\n]*)$""",
        RegexOptions.Compiled);

    private static readonly Regex MapperHeader = new(
        """\bclass\s+(?<name>\w+)[^{};"]*?\bincludes\b[^{};"]*?\bMapper<(?<types>(?:[^<>{}]|<(?<depth>)|>(?<-depth>))+)>""",
        RegexOptions.Compiled);

    private static readonly Regex Converter = new(
        @"\bstatic\s+func\s+(?<name>\w+)\s*\(\s*\w+\s*:\s*[^,()]+\)\s*->\s*(?<returns>[^{;\r\n]+)",
        RegexOptions.Compiled);

    private static readonly (string Name, string Snippet, string Detail)[] Attributes =
    [
        ("Map", "Map(\"$1\", \"$2\")", "source path to target path"),
        ("Ignore", "Ignore(\"$1\")", "target member that is left out"),
        ("IgnoreSource", "IgnoreSource(\"$1\")", "source member that is not read back"),
        ("Constant", "Constant(\"$1\", \"$2\")", "fixed value of a target member"),
        ("Default", "Default(\"$1\", \"$2\")", "value when the source yields none"),
        ("Uses", "Uses(\"$1\")", "mapper of a pair of nested types")
    ];

    private sealed record Mapper(string Name, string Source, string Target, int HeaderEnd);

    public static bool IsArgument(string text, int offset) =>
        Argument.IsMatch(LineBefore(text, offset)) && MapperAfter(text, offset) is not null;

    // The attributes of a mapper, when the caret stands in an attribute of a class that includes `Mapper`.
    public static IReadOnlyList<CompletionItem> AttributeItems(string text, int offset) =>
        MapperAfter(text, offset) is null
            ? []
            : Attributes.Select((attribute, index) => new CompletionItem
            {
                Label = attribute.Name,
                Kind = CompletionItemKind.Class,
                Detail = "Mapper: " + attribute.Detail,
                SortText = $"!{index}",
                InsertText = attribute.Snippet,
                InsertTextFormat = InsertTextFormat.Snippet
            }).ToList();

    public static IReadOnlyList<CompletionItem> ArgumentItems(CompilationUnit? current,
        IReadOnlyList<CompilationUnit> units, string text, int offset, IReadOnlyList<string> assemblies)
    {
        var match = Argument.Match(LineBefore(text, offset));
        if (!match.Success || MapperAfter(text, offset) is not { } mapper)
            return [];

        var position = match.Groups["previous"].Captures.Count;
        var typed = match.Groups["typed"].Value;
        var root = (match.Groups["attribute"].Value, position) switch
        {
            ("Map", 0) or ("IgnoreSource", 0) => mapper.Source,
            ("Map", 1) or ("Ignore" or "Constant" or "Default", 0) => mapper.Target,
            _ => null
        };

        if (root is not null)
            return Path(root, typed, current, units, assemblies);

        return (match.Groups["attribute"].Value, position) switch
        {
            ("Map", 2 or 3) => Converters(text, mapper),
            ("Uses", 0) => MapperHeader.Matches(text)
                .Select(other => other.Groups["name"].Value)
                .Distinct(StringComparer.Ordinal)
                .Select(name => new CompletionItem { Label = name, Kind = CompletionItemKind.Class, Detail = "mapper" })
                .ToList(),
            _ => []
        };
    }

    // The members that continue a dotted path which starts at `root`.
    private static IReadOnlyList<CompletionItem> Path(string root, string typed, CompilationUnit? current,
        IReadOnlyList<CompilationUnit> units, IReadOnlyList<string> assemblies)
    {
        var type = root;

        foreach (var segment in typed.Split('.')[..^1])
        {
            var member = Members(type).FirstOrDefault(item => item.Label == segment);
            if (member?.Detail is null)
                return [];

            type = member.Detail;
        }

        return Members(type);

        List<CompletionItem> Members(string name) =>
            MixinTypeReference.Members(name.Split('<')[0].Trim(), current, units, assemblies, publicOnly: true);
    }

    // The static methods of the mapper with one parameter.
    private static IReadOnlyList<CompletionItem> Converters(string text, Mapper mapper)
    {
        var open = text.IndexOf('{', mapper.HeaderEnd);
        if (open < 0)
            return [];

        var depth = 0;
        var end = open;
        while (end < text.Length && (depth += text[end] switch { '{' => 1, '}' => -1, _ => 0 }) > 0)
            end++;

        return Converter.Matches(text[open..end])
            .Select(method => new CompletionItem
            {
                Label = method.Groups["name"].Value,
                Kind = CompletionItemKind.Method,
                Detail = "-> " + method.Groups["returns"].Value.Trim()
            })
            .ToList();
    }

    // The mapper the attribute at the caret belongs to: the class that follows, with no body in between.
    private static Mapper? MapperAfter(string text, int offset)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var header = MapperHeader.Match(text, caret);
        if (!header.Success || text.AsSpan(caret, header.Index - caret).IndexOfAny('{', '}') >= 0)
            return null;

        var types = header.Groups["types"].Value;
        var depth = 0;

        for (var index = 0; index < types.Length; index++)
        {
            depth += types[index] switch { '<' => 1, '>' => -1, _ => 0 };

            if (types[index] == ',' && depth == 0)
            {
                return new Mapper(header.Groups["name"].Value, types[..index].Trim(), types[(index + 1)..].Trim(),
                    header.Index + header.Length);
            }
        }

        return null;
    }

    private static string LineBefore(string text, int offset)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        return text[start..caret];
    }
}