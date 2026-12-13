using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;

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
        while (start > 0 && IsIdentifierChar(text[start - 1]))
            start--;

        return start > 0 && text[start - 1] == '#';
    }

    public static IEnumerable<CompletionItem> GetItems(BufferManager buffers, CompilationUnit current,
        IEnumerable<MacroDeclaration> libraryMacros)
    {
        var units = buffers.GetBuffers().ToList();
        var imports = ImportedNamespaces(current);

        // Without any import every document in the folder is considered, so completion is not empty while typing.
        var includeAll = imports.Count == 0;

        var macros = units
            .Where(unit => ReferenceEquals(unit, current) || includeAll || IsImported(imports, ModuleOf(unit)))
            .SelectMany(MacrosOf)
            .Concat(libraryMacros)
            .Select(macro => macro.Signature.Name.Name)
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

    private static string? ModuleOf(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<ModuleDeclaration>().FirstOrDefault()?.Canonicalize();

    private static List<string> ImportedNamespaces(CompilationUnit unit) =>
        unit.Declarations.Children
            .OfType<ImportStatement>()
            .Select(statement => DottedName(statement.Expression))
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();

    // A namespace is imported when it names the module itself or one of its parents, or ends in `.*`.
    private static bool IsImported(IEnumerable<string> imports, string? module)
    {
        if (module is null)
            return false;

        foreach (var import in imports)
        {
            var path = import.EndsWith(".*", StringComparison.Ordinal) ? import[..^2] : import;

            if (module.Equals(path, StringComparison.Ordinal) ||
                module.StartsWith(path + ".", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string? DottedName(AstNode? node) => node switch
    {
        Identifier identifier => identifier.Name,
        BinaryOperatorExpression { Operator: "." } binary =>
            DottedName(binary.Left) is { } left && DottedName(binary.Right) is { } right ? left + "." + right : null,
        _ => null
    };

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
