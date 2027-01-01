using System.Reflection;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Collects macros from referenced libraries. Each library stores its macro source in a MacroLibAttribute,
// the same source the compiler reads, so the editor offers the same macros the build uses.
public static class MacroLibrary
{
    private const string AttributeName = "Socordia.Core.CompilerService.MacroLibAttribute";

    // Reads the macros of every assembly the project can reach, directly or through project references.
    public static IEnumerable<MacroDeclaration> LoadFrom(IEnumerable<string> assemblyPaths)
    {
        foreach (var path in assemblyPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;

            var source = ReadMacroSource(path);
            if (source is null)
                continue;

            if (LibrarySources.Parse(source) is not { } unit)
                continue;
            foreach (var macro in unit.Declarations.Children.OfType<MacroDeclaration>())
                yield return macro;
        }
    }

    // Reads the attribute through reflection. Only metadata is read, so no code from the library runs.
    private static string? ReadMacroSource(string assemblyPath)
    {
        var assembly = Assembly.LoadFrom(assemblyPath);
        var attribute = assembly.GetCustomAttributesData()
            .FirstOrDefault(a => a.AttributeType.FullName == AttributeName);

        return attribute is { ConstructorArguments.Count: 1 }
            ? attribute.ConstructorArguments[0].Value as string
            : null;
    }
}
