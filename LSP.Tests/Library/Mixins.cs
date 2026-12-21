using Socordia.Core.CompilerService;
using Socordia.Core.CompilerService.Templates;

namespace Socordia.LSP.Tests.Library;

// Mixins as the compiler leaves them in an assembly: the declaration becomes a type, MixinAttribute says which kinds
// of type the mixin fits, and `Describe` returns the template the editor shows and applies.
[Mixin(MixinKinds.Class | MixinKinds.Struct)]
public abstract class Print
{
    private const string PrintSource = """
        mixin Print
        {
            implement SELF
            {
                func Print() -> string
                {
                    return "hi";
                }
            }
        }
        """;

    [Template]
    public static MixinTemplate Describe()
    {
        var builder = new MixinTemplateBuilder();
        builder.Name("Print");
        builder.Source(PrintSource);
        builder.Kinds((int)(MixinKinds.Class | MixinKinds.Struct));
        builder.Member((int)MixinMemberKind.Function);
        builder.Literal("func Print() -> string\n{\n    return \"hi\";\n}");
        return builder.Build();
    }
}

[Mixin(MixinKinds.Interface)]
public abstract class Describe
{
}