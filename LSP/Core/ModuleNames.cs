using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Core;

// The dotted name of the module a document declares, and the modules it imports.
public static class ModuleNames
{
    public static string? Of(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<ModuleDeclaration>().FirstOrDefault()?.Canonicalize();

    // The modules the document imports, in the order they are written and without duplicates.
    public static IEnumerable<string> ImportsOf(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<ImportStatement>()
            .Select(statement => PathOf(statement.Expression))
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.Ordinal);

    // Flattens the chain of identifiers the parser builds for a dotted name such as `Socordia.Base.Units`.
    public static string PathOf(AstNode node) => node switch
    {
        Identifier identifier => identifier.Name,
        BinaryOperatorExpression { Operator: "." } binary => Join(PathOf(binary.Left), PathOf(binary.Right)),
        _ => node.ToString() ?? string.Empty
    };

    private static string Join(string left, string right) =>
        left.Length == 0 ? right : right.Length == 0 ? left : $"{left}.{right}";
}
