using Socordia.Core.CompilerService;

namespace Socordia.LSP.Tests.Library;

// Mixins as the compiler leaves them in an assembly: the declaration becomes an empty type, and MixinAttribute says
// which kinds of type the mixin fits. The editor offers a mixin by these types, so it finds them without the source.
[Mixin(MixinKinds.Class | MixinKinds.Struct)]
public abstract class Print
{
}

[Mixin(MixinKinds.Interface)]
public abstract class Describe
{
}
