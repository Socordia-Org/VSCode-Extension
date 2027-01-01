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

    private static readonly Regex MixinHeader = new(@"\bmixin\s+\w+\s*<(?<parameters>[^({]*)>", RegexOptions.Compiled);

    public static bool IsAt(string text, int offset)
    {
        var line = LineBefore(text, offset);
        return MemberName.IsMatch(line) || PathMember.IsMatch(line) || TypeName.IsMatch(line);
    }

    public static IEnumerable<CompletionItem> GetItems(CompilationUnit? current, IReadOnlyList<CompilationUnit> units,
        string text, int offset, IReadOnlyList<string> assemblies)
    {
        var line = LineBefore(text, offset);

        if (MemberName.Match(line) is { Success: true } named)
            return Members(named.Groups["type"].Value, current, units, assemblies);

        if (PathMember.Match(line) is { Success: true } path
            && Members(path.Groups["type"].Value, current, units, assemblies) is { Count: > 0 } members)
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
