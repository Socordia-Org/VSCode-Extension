using Socordia.CodeAnalysis.Mixins;
using Socordia.Semantics;

namespace Socordia.LSP.Core;

// The definition of a mixin as the editor shows it. A mixin of an open document is shown as it is written there; one of
// a library is rendered from the template its type carries, because the declaration itself left the assembly.
public static class MixinDefinitions
{
    public static string? Of(string name, SemanticModel model)
    {
        var candidate = model.GetMixins()
            .FirstOrDefault(mixin => string.Equals(mixin.Name, name, StringComparison.Ordinal));

        if (candidate is null)
            return null;

        if (candidate.Declaration is { } declaration && candidate.Unit is { } unit)
            return MixinSourceText.DeclarationSource(declaration, unit.Document.Text.ToString());

        return candidate.Template?.ToSource();
    }

    // The definition as a code block, so the editor highlights it as Socordia source.
    public static string Markup(string definition) => $"```scs\n{definition}\n```";
}