using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Macros;

namespace Socordia.LSP.Core;

// After `#` only macro names fit, so the macros in scope are offered there and nothing else. In scope are the
// document's own macros, the macros of imported documents and the macros of the referenced libraries.
public static class MacroCompletion
{
    public static bool IsMacroCall(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length)
            return false;

        var start = offset;
        while (start > 0 && TextSearch.IsIdentifierPart(text[start - 1]))
            start--;

        return start > 0 && text[start - 1] == '#';
    }

    // True inside the first argument of `#typesWithAttribute(`, where the name of a marker attribute goes. The nearest
    // unmatched `(` decides: it must be the call's own parenthesis, and no comma may separate it from the caret.
    public static bool IsTypesWithAttributeMarker(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length)
            return false;

        var depth = 0;
        for (var index = offset - 1; index >= 0; index--)
        {
            switch (text[index])
            {
                case ')':
                    depth++;
                    break;
                case '(' when depth > 0:
                    depth--;
                    break;
                case '(':
                    return EndsWithMacroName(text, index, "#typesWithAttribute");
                case ',' when depth == 0:
                case ';':
                case '{':
                case '}':
                    return false;
            }
        }

        return false;
    }

    private static bool EndsWithMacroName(string text, int index, string name)
    {
        var end = index;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
            end--;

        return end >= name.Length && string.CompareOrdinal(text, end - name.Length, name, 0, name.Length) == 0;
    }

    public static IEnumerable<CompletionItem> GetItems(BufferManager buffers, CompilationUnit current,
        IEnumerable<MacroDeclaration> libraryMacros) => GetItems(buffers.GetBuffers(), current, libraryMacros);

    // `libraryNamespace` is the namespace the library macros belong to. They are offered only when it is imported, and
    // null leaves them unfiltered for callers that do not know their namespace.
    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, CompilationUnit current,
        IEnumerable<MacroDeclaration> libraryMacros, string? libraryNamespace = null) =>
        GetItems(units, current, [(libraryNamespace, libraryMacros)]);

    // Each library's macros are offered only when the library's namespace is imported. A group without a namespace is
    // offered as it is.
    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, CompilationUnit current,
        IEnumerable<(string? Namespace, IEnumerable<MacroDeclaration> Macros)> libraryGroups)
    {
        var imports = ModuleNames.ImportPathsOf(current);

        // Without any import every document in the folder is considered, so completion is not empty while typing.
        var includeAll = imports.Count == 0;

        var macros = units
            .Where(unit => ReferenceEquals(unit, current) || includeAll
                           || imports.Any(import => ModuleNames.Covers(import, ModuleOf(unit))))
            .Append(current)
            .SelectMany(MacrosOf)
            .Concat(libraryGroups
                .Where(group => group.Namespace is null || includeAll || imports.Any(import => import.Path == group.Namespace))
                .SelectMany(group => group.Macros))
            .Select(macro => macro.Signature.Name.Name)
            .Concat(MacroExpander.BuiltinMacroNames)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        return macros.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Function,
            Detail = "macro"
        });
    }

    private static IEnumerable<MacroDeclaration> MacrosOf(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<MacroDeclaration>();

    private static string? ModuleOf(CompilationUnit unit) => ModuleNames.Of(unit);

}
