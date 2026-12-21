using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Mixins;

namespace Socordia.LSP.Core;

// The definition of a mixin as the editor shows it. A mixin of an open document is shown as it is written there; one of
// a library is rendered from the template its type carries, because the declaration itself left the assembly.
public static class MixinDefinitions
{
    public static string? Of(string name, IEnumerable<CompilationUnit> units, IEnumerable<string> assemblies)
    {
        foreach (var unit in units)
        {
            var text = unit.Document.Text.ToString();

            foreach (var mixin in unit.Declarations.Children.OfType<MixinDeclaration>())
            {
                if (!string.Equals(mixin.Name, name, StringComparison.Ordinal))
                    continue;

                return MixinSourceText.DeclarationSource(mixin, text);
            }
        }

        return MixinCatalog.FromAssemblies(assemblies)
            .FirstOrDefault(mixin => string.Equals(mixin.Name, name, StringComparison.Ordinal))
            ?.Template?.ToSource();
    }

    // The definition as a code block, so the editor highlights it as Socordia source.
    public static string Markup(string definition) => $"```scs\n{definition}\n```";
}