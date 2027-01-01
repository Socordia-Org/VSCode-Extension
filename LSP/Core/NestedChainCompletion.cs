using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Members after a call chain that starts at a nested type, such as `Export.Builder::new().WithInput("a").`. The stages of
// two builders share their names, so each step is looked up beside the type it was called on, not by name alone.
internal static class NestedChainCompletion
{
    private static readonly Regex Start = new(@"^(?<type>\w+(?:\.\w+)+)::new\s*(?=\()", RegexOptions.Compiled);

    private static readonly Regex Step = new(@"\G\s*\.\s*(?<name>\w+)\s*(?=\()", RegexOptions.Compiled);

    private static readonly Regex Variable = new(@"^(?<name>\w+)(?<rest>(?:\s*\.[\s\S]*)?)$", RegexOptions.Compiled);

    // Null when the receiver is no such chain, so the ordinary member completion applies.
    public static IReadOnlyList<CompletionItem>? TryGetItems(string receiver, IEnumerable<CompilationUnit> units,
        string text, int offset)
    {
        var before = text[..Math.Clamp(offset, 0, text.Length)];
        var chain = receiver;

        // A kept stage, `let inputSet = Export.Builder::new()…;`, stands for the chain it was initialized with.
        for (var depth = 0; depth < 8 && !Start.IsMatch(chain); depth++)
        {
            if (Variable.Match(chain) is not { Success: true } variable)
                return null;

            var binding = Regex.Matches(before,
                $@"\blet\s+(?:mut\s+)?{variable.Groups["name"].Value}\s*=\s*(?<value>[^;]+);").LastOrDefault();
            if (binding is null)
                return null;

            chain = binding.Groups["value"].Value.Trim() + variable.Groups["rest"].Value;
        }

        if (Start.Match(chain) is not { Success: true } start)
            return null;

        var names = start.Groups["type"].Value.Split('.');
        var owner = units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
            .FirstOrDefault(type => type.Name == names[0]);
        foreach (var name in names[1..^1])
            owner = Nested(owner, name);

        var current = Nested(owner, names[^1]);
        var index = AfterArguments(chain, start.Length);

        while (current is not null && index < chain.Length && Step.Match(chain, index) is { Success: true } step)
        {
            var method = current.Children.OfType<FunctionDefinition>()
                .FirstOrDefault(function => function.Signature.Name.Name == step.Groups["name"].Value);
            var result = method?.Signature.ReturnType?.ToString();

            current = result is null ? null : Nested(owner, result);
            index = AfterArguments(chain, step.Index + step.Length);
        }

        // The chain left the nested types, such as after `Build()`.
        if (current is null || index < chain.TrimEnd().Length)
            return null;

        return current.Children.OfType<FunctionDefinition>()
            .Where(function => !function.HasModifier(Modifier.Static) && !function.HasModifier(Modifier.Private)
                               && !function.Signature.Name.Name.StartsWith('.'))
            .Select(function => new CompletionItem
            {
                Label = function.Signature.Name.Name,
                Kind = CompletionItemKind.Method,
                Detail = SymbolFormat.Detail(function.Signature)
            })
            .ToList();
    }

    private static ClassDeclaration? Nested(ClassDeclaration? owner, string name) =>
        owner?.Children.OfType<ClassDeclaration>().FirstOrDefault(type => type.Name == name);

    // The position after the parenthesized arguments that open at `open`, skipping strings.
    private static int AfterArguments(string text, int open)
    {
        var depth = 0;

        for (var index = open; index < text.Length; index++)
        {
            if (text[index] is '"' or '\'')
            {
                var quote = text[index];
                for (index++; index < text.Length && text[index] != quote; index++)
                {
                    if (text[index] == '\\')
                        index++;
                }
            }
            else if (text[index] == '(')
            {
                depth++;
            }
            else if (text[index] == ')' && --depth == 0)
            {
                return index + 1;
            }
        }

        return text.Length;
    }
}
