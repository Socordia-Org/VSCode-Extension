using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The catalog reads a library's mixins from their template, which the signature help of an include relies on.
public class LibraryMixinCatalogTests
{
    [Fact]
    public void LibraryMixin_IsReadWithItsTemplate()
    {
        var mixins = MixinCatalog.FromAssemblies([typeof(Library.HoldsMixin).Assembly.Location]).ToList();

        var mixin = Assert.Single(mixins, candidate => candidate.Name == "Holds");
        Assert.NotNull(mixin.Template);
    }
}
