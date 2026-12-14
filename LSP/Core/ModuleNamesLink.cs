namespace Socordia.LSP;

// Connects the language server's namespace index to the shared module rules. The rules are in the built-in analyzers, which
// do not index assemblies themselves, so the index is given to them once.
public static class ModuleNamesLink
{
    public static void Connect() => Socordia.LSP.Core.ModuleNames.KnownNamespacesOf = Utils.KnownNamespaces;
}
