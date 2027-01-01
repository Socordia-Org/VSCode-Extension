using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Mixins;

namespace Socordia.LSP.Core;

// The places where a mixin names another type: `of:`, `$typeof(…)` and `$hasMemberOf(…)`. Read from the text, so
// completion works while the mixin is incomplete.
internal static class MixinTypeReference
{
    private static readonly Regex MemberName = new(
        """\$hasMemberOf\(\s*(?<type>[\w.]+)(?:<[^()]*>)?\s*,\s*["']\w*$""", RegexOptions.Compiled);

    private static readonly Regex PathMember = new(@"\$typeof\(\s*(?<type>[\w.]+)\.\w*$", RegexOptions.Compiled);

    private static readonly Regex TypeName = new(
        @"(?:\$(?:fields|properties|members|parameters)\([^(){}]*\bof:\s*|\$(?:typeof|hasMemberOf)\(\s*)[\w.]*$",
        RegexOptions.Compiled);

    private static readonly Regex MixinHeader = new(@"\bmixin\s+(?<name>\w+)\s*<(?<parameters>[^({]*)>",
        RegexOptions.Compiled);

    public static bool IsAt(string text, int offset)
    {
        var line = LineBefore(text, offset);
        return MemberName.IsMatch(line) || PathMember.IsMatch(line) || TypeName.IsMatch(line);
    }

    public static IEnumerable<CompletionItem> GetItems(CompilationUnit? current, IReadOnlyList<CompilationUnit> units,
        string text, int offset, IReadOnlyList<string> assemblies)
    {
        var line = LineBefore(text, offset);
        var recovered = units.Prepend(WithoutCaretLine(current, text, offset)).ToList();

        if (MemberName.Match(line) is { Success: true } named)
            return PathMembers(named.Groups["type"].Value, current, recovered, text, offset, assemblies);

        if (PathMember.Match(line) is { Success: true } path
            && PathMembers(path.Groups["type"].Value, current, recovered, text, offset, assemblies) is { Count: > 0 } members)
        {
            return members;
        }

        var typeParameters = MixinHeader.Matches(text[..offset]).LastOrDefault()?.Groups["parameters"].Value
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(parameter => new CompletionItem
            {
                Label = parameter.Split(['=', ' '])[0].TrimEnd('.'),
                Kind = CompletionItemKind.TypeParameter,
                Detail = "type parameter"
            }) ?? [];

        return typeParameters.Concat(GenericTypeCompletion.VisibleTypeItems(current, units, assemblies)).ToList();
    }

    // The half-typed line can hide the declarations after it from the parser, so the document is read without it too.
    private static CompilationUnit WithoutCaretLine(CompilationUnit? current, string text, int offset)
    {
        var start = offset - LineBefore(text, offset).Length;
        var end = text.IndexOf('\n', offset);

        return CompilationUnit.FromText(current?.Document.Name ?? "caret.scs",
            text[..start] + (end < 0 ? string.Empty : text[end..]));
    }

    // The members at the end of `path`: a type or type parameter, possibly followed by members of it.
    private static List<CompletionItem> PathMembers(string path, CompilationUnit? current,
        IReadOnlyList<CompilationUnit> units, string text, int offset, IReadOnlyList<string> assemblies)
    {
        var segments = path.Split('.');

        // The type can be written with its full name, so the longest start that names one wins.
        for (var start = segments.Length; start > 0; start--)
        {
            var name = string.Join('.', segments[..start]);
            var types = BoundTypes(name, current, units, text, offset) ?? [name];

            foreach (var segment in segments[start..])
            {
                types = types.SelectMany(type => Members(Bare(type), current, units, assemblies))
                    .Where(member => member.Label == segment && member.Detail is not null)
                    .Select(member => member.Detail!)
                    .Distinct()
                    .ToList();
            }

            var members = types.SelectMany(type => Members(Bare(type), current, units, assemblies))
                .DistinctBy(member => member.Label)
                .ToList();

            if (members.Count > 0)
                return members;
        }

        return [];

        static string Bare(string type) => type.Split('<')[0].Trim();
    }

    // What a type parameter of the enclosing mixin can stand for: the argument of each include, its default and its
    // constraints. Null when the name is no type parameter.
    private static List<string>? BoundTypes(string name, CompilationUnit? current,
        IReadOnlyList<CompilationUnit> units, string text, int offset)
    {
        var mixin = MixinHeader.Matches(text[..offset]).LastOrDefault();
        if (mixin is null)
            return null;

        var parameters = SplitTypes(mixin.Groups["parameters"].Value)
            .Select(parameter => parameter.Split('=', 2, StringSplitOptions.TrimEntries))
            .ToList();
        var index = parameters.FindIndex(parameter => parameter[0].TrimEnd('.') == name);
        if (index < 0)
            return null;

        var include = new Regex(
            $@"\bincludes\b[^{{}};]*?\b{mixin.Groups["name"].Value}\s*<(?<types>(?:[^<>{{}};]|<(?<depth>)|>(?<-depth>))+)>");
        var types = units.Where(unit => unit != current && unit.Document.Name != current?.Document.Name)
            .Select(unit => unit.Document.Text.ToString())
            .Prepend(text)
            .SelectMany(source => include.Matches(source))
            .Select(match => SplitTypes(match.Groups["types"].Value))
            .Where(arguments => index < arguments.Count)
            .Select(arguments => arguments[index])
            .ToList();

        if (parameters[index].Length > 1)
            types.Add(parameters[index][1]);

        var constraint = Regex.Match(text[mixin.Index..], $@"^[^{{]*?\bwhere\s+{name}\s*:\s*(?<types>[^{{]*?)(?=\bwhere\b|\{{)");
        if (constraint.Success)
            types.AddRange(SplitTypes(constraint.Groups["types"].Value));

        return types.Distinct().ToList();
    }

    private static List<string> SplitTypes(string list)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;

        for (var index = 0; index <= list.Length; index++)
        {
            if (index == list.Length || list[index] == ',' && depth == 0)
            {
                result.Add(list[start..index].Trim());
                start = index + 1;
            }
            else
            {
                depth += list[index] switch { '<' => 1, '>' => -1, _ => 0 };
            }
        }

        return result;
    }

    internal static List<CompletionItem> Members(string typeName, CompilationUnit? current,
        IReadOnlyList<CompilationUnit> units, IReadOnlyList<string> assemblies, bool publicOnly = false)
    {
        var types = (current is null ? units : units.Prepend(current))
            .SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
            .ToList();
        var items = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        var pending = new Queue<string>([typeName]);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        while (pending.TryDequeue(out var name))
        {
            var simple = name[(name.LastIndexOf('.') + 1)..];
            if (!visited.Add(simple))
                continue;

            var type = types.FirstOrDefault(candidate => candidate.Name == simple)
                       ?? ReferencedType.Of(name, assemblies);
            if (type is null)
                continue;

            var declarations = type.Children.Concat((current is null ? units : units.Prepend(current))
                .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
                .Where(block => block.Target.ToString()!.Split('<')[0] == type.Name)
                .SelectMany(block => block.Members))
                .OfType<Declaration>()
                .Where(member => !publicOnly || !member.HasModifier(Modifier.Private)
                    && !member.HasModifier(Modifier.Protected) && !member.HasModifier(Modifier.Static))
                .ToList();

            foreach (var field in declarations.OfType<VariableStatement>())
                Add(field.Name, field.Type?.ToString(), CompletionItemKind.Field);

            foreach (var property in declarations.OfType<PropertyDeclaration>())
                Add(property.Name.ToString(), property.Type?.ToString(), CompletionItemKind.Property);

            foreach (var parameter in type.PrimaryParameters)
                Add(parameter.Name.ToString(), parameter.Type.ToString(), CompletionItemKind.Field);

            foreach (var inheritance in type.Implementations)
                pending.Enqueue(inheritance.ToString()!.Split('<')[0]);
        }

        return items.Values.ToList();

        void Add(string label, string? type, CompletionItemKind kind) =>
            items.TryAdd(label, new CompletionItem { Label = label, Kind = kind, Detail = type });
    }

    private static string LineBefore(string text, int offset)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        return text[start..caret];
    }
}
