using Socordia.LSP;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Auto-import, namespace completion, and mixin/member helpers must only reflect the requesting project's assemblies,
// even after another project's assemblies have warmed the shared LibraryIndex cache.
public class ProjectLibraryIsolationTests
{
    private static readonly string CorePath = typeof(System.Console).Assembly.Location;
    private static readonly string TestLibPath = typeof(Library.HoldsMixin).Assembly.Location;

    [Fact]
    public void UtilsAndNamespaceCompletion_DoNotLeakWarmedProjectLibraryIntoUnreferencedProject()
    {
        for (var i = 0; i < 2; i++)
        {
            // Warm with the test library first.
            Assert.Contains("Socordia.LSP.Tests.Library", Utils.KnownNamespaces([TestLibPath]));
            Assert.Contains("Socordia.LSP.Tests.Library", Utils.NamespacesDeclaring("HoldsMixin", [TestLibPath]));
            Assert.Contains(MixinCatalog.FromAssemblies([TestLibPath]), mixin => mixin.Name == "Holds");

            var warmedItems = NamespaceCompletion.GetItems("Socordia.LSP.Tests", [TestLibPath])
                .Select(item => item.Label)
                .ToList();
            Assert.Contains("Library", warmedItems);

            // An unreferenced project must not see the warmed library's namespace, type, mixin, or auto-import target.
            Assert.DoesNotContain("Socordia.LSP.Tests.Library", Utils.KnownNamespaces([CorePath]));
            Assert.Empty(Utils.NamespacesDeclaring("HoldsMixin", [CorePath]));
            Assert.DoesNotContain(Utils.KnownLibraryTypes([CorePath]), type => type.Name == "HoldsMixin");
            Assert.DoesNotContain(MixinCatalog.FromAssemblies([CorePath]), mixin => mixin.Name == "Holds");
            Assert.DoesNotContain("Library",
                NamespaceCompletion.GetItems("Socordia.LSP.Tests", [CorePath]).Select(item => item.Label));
            Assert.Empty(Utils.SuggestNamespace("Socordia.LSP.Tests.", [CorePath]));
        }
    }
}
