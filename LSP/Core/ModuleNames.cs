using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// The dotted name of the module a document declares, or null when it has none.
public static class ModuleNames
{
    public static string? Of(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<ModuleDeclaration>().FirstOrDefault()?.Canonicalize();
}
