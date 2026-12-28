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

    public static IEnumerable<CompletionItem> GetItems(BufferManager buffers, CompilationUnit current,
        IEnumerable<MacroDeclaration> libraryMacros) => GetItems(buffers.GetBuffers(), current, libraryMacros);

    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, CompilationUnit current,
        IEnumerable<MacroDeclaration> libraryMacros)
    {
        var imports = ModuleNames.ImportPathsOf(current);

        // Without any import every document in the folder is considered, so completion is not empty while typing.
        var includeAll = imports.Count == 0;

        var macros = units
            .Where(unit => ReferenceEquals(unit, current) || includeAll
                           || imports.Any(import => ModuleNames.Covers(import, ModuleOf(unit))))
            .Append(current)
            .SelectMany(MacrosOf)
            .Concat(libraryMacros)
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
