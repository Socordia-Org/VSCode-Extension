using Socordia.Core.CompilerService;
using Socordia.Core.CompilerService.Templates;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

// A mixin a referenced library declares. The compiler gives every mixin declaration a type of its own and marks it
// with MixinAttribute, so the mixin is found without the declaration's source, which the expansion removed. The type's
// `Describe` method returns the template the editor shows and applies.
public sealed record LibraryMixin(string Name, string? Namespace, MixinKinds Kinds, MixinTemplate? Template);

// Reads the mixins of the project's libraries through the shared library index. The template is read by calling the
// method the compiler wrote, so a library's mixin is known to the editor exactly as the build knows it.
public static class MixinCatalog
{
    public static IEnumerable<LibraryMixin> FromAssemblies(IEnumerable<string> assemblyPaths) =>
        LibraryIndex.MixinTypes(assemblyPaths, includeImplicit: false)
            .Select(mixin => new LibraryMixin(mixin.Name, mixin.Namespace, mixin.Kinds, mixin.Template));
}