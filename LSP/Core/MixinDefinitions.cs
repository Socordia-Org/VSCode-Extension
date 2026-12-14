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

                if (Source(mixin, text) is { } source)
                    return source;
            }
        }

        return MixinCatalog.FromAssemblies(assemblies)
            .FirstOrDefault(mixin => string.Equals(mixin.Name, name, StringComparison.Ordinal))
            ?.Template?.ToSource();
    }

    // The declaration as written, with the annotations that precede it: they are what the target gains as well.
    private static string? Source(MixinDeclaration mixin, string text)
    {
        if (mixin.Span is not { } span || span.Start < 0 || span.End > text.Length)
            return null;

        var annotations = string.Concat(mixin.Annotations.Select(annotation =>
            MixinSourceText.AnnotationText(annotation) + "\n"));

        return annotations + text[span.Start..span.End];
    }

    // The definition as a code block, so the editor highlights it as Socordia source.
    public static string Markup(string definition) => $"```scs\n{definition}\n```";
}