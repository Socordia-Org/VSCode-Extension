using Socordia.Core.CompilerService;
using Socordia.Core.CompilerService.Templates;

namespace Socordia.LSP.Tests.Library;

// A mixin of a library, written as the compiler writes one: its template names the type parameters with their defaults
// and the parameters, so the editor shows it in a library's signature help.
[Mixin(MixinKinds.Class)]
public abstract class HoldsMixin
{
    [Template]
    public static MixinTemplate Describe()
    {
        var builder = new MixinTemplateBuilder();
        builder.Name("Holds");
        builder.Kinds((int)MixinKinds.Class);
        builder.TypeParameter("T");
        builder.TypeParameter("U");
        builder.TypeParameterDefault("U", "string");
        builder.Parameter("size", "i32", string.Empty);
        return builder.Build();
    }
}
