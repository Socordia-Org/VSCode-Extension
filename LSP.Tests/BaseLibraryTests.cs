using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The base library is referenced by every loose program and its modules are imported by default, so its units,
// macros, mixins and tags are available without a reference or an import.
public class BaseLibraryTests
{
    private const string Path = @"C:\project\main.scs";

    private static string BaseLibrary => SocordiaC.LooseProgram.BaseLibraryPath();

    [Fact]
    public void Workspace_ReferencesTheBaseLibrary_WithoutAProject()
    {
        Assert.True(File.Exists(BaseLibrary), $"The base library was not found at '{BaseLibrary}'.");

        var workspace = new Workspace(new BufferManager());

        Assert.Contains(workspace.AssembliesFor(Path), path => string.Equals(path, BaseLibrary, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnitsOfTheBaseLibrary_AreOfferedWithoutAnImport()
    {
        ModuleNamesLink.Connect();
        const string text = "func main() { }\n";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);

        var labels = UnitCompletion.GetItems(unit, [unit], [BaseLibrary])
            .Select(item => item.Label)
            .ToList();

        Assert.Contains("m", labels);
    }

    [Fact]
    public void MixinsOfTheBaseLibrary_AreOfferedWithoutAnImport()
    {
        ModuleNamesLink.Connect();

        var labels = MixinCompletion.GetItems([], [], [BaseLibrary])
            .Select(item => item.Label)
            .ToList();

        Assert.Contains("Equality", labels);
        Assert.Contains("Copy", labels);
        Assert.Contains("TryIndex", labels);
    }

    [Fact]
    public void MacrosOfTheBaseLibrary_AreLoadedWithoutAnImport()
    {
        var names = MacroLibrary.LoadFrom([BaseLibrary])
            .Select(macro => macro.Signature.Name.Name)
            .ToList();

        Assert.Contains("len", names);
    }

    [Fact]
    public void TagsOfTheBaseLibrary_AreAvailableWithoutAnImport()
    {
        var names = TagCompletion.AllTags([BaseLibrary])
            .Select(tag => tag.Name)
            .ToList();

        Assert.Contains("positive", names);
    }
}
