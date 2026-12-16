using System.Collections.Concurrent;
using System.Reflection;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// A unit type or unit group that fits after the `unit` keyword.
public sealed record UnitInfo(string Name, string? Namespace, bool IsGroup, string Declaration);

// After `unit` the type name must be a unit type or a unit group, so only those are offered. Units come from the
// visible documents and from unit types in referenced assemblies, which carry a MeasureAttribute.
public static class UnitCompletion
{
    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<UnitInfo> Items)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    // True when the caret sits after the `unit` keyword in a position where a type name is expected, such as
    // `x: unit |`, `-> unit |`, `as unit |`, or `Box<unit |`.
    public static bool IsUnitTypePosition(string text, int offset)
    {
        var index = Math.Clamp(offset, 0, text.Length);

        // Skip the unit name being typed.
        while (index > 0 && TextSearch.IsIdentifierPart(text[index - 1]))
            index--;

        var typedStart = index;

        // Skip the whitespace between `unit` and the typed name. Without it, the word is `unitX`, not the keyword.
        while (index > 0 && char.IsWhiteSpace(text[index - 1]))
            index--;

        if (index == typedStart)
            return false;

        var unitEnd = index;
        var unitStart = unitEnd;
        while (unitStart > 0 && TextSearch.IsIdentifierPart(text[unitStart - 1]))
            unitStart--;

        if (!string.Equals(text[unitStart..unitEnd], "unit", StringComparison.Ordinal))
            return false;

        var beforeEnd = unitStart;
        while (beforeEnd > 0 && char.IsWhiteSpace(text[beforeEnd - 1]))
            beforeEnd--;

        var before = text[..beforeEnd].TrimEnd();

        return before.EndsWith(':') || before.EndsWith("->") || before.EndsWith('<') ||
               before.EndsWith(',') || before.EndsWith('(') ||
               before == "as" || before.EndsWith(" as");
    }

    public static IEnumerable<CompletionItem> GetItems(CompilationUnit current, IEnumerable<CompilationUnit> units,
        IEnumerable<string> assemblies)
    {
        var currentModule = ModuleNames.Of(current);
        var all = units.ToList();
        var imports = ModuleNames.ImportedModules(current, all, assemblies);

        var source = all
            .Where(unit => FunctionCatalog.IsVisible(current, unit, currentModule, imports))
            .SelectMany(unit => SourceUnits(unit, ModuleNames.Of(unit)));

        var library = FromAssemblies(assemblies)
            .Where(unit => IsVisible(unit.Namespace, currentModule, imports));

        return source
            .Concat(library)
            .DistinctBy(unit => unit.Name)
            .OrderBy(unit => unit.Name, StringComparer.Ordinal)
            .Select(ToItem);
    }

    private static IEnumerable<UnitInfo> SourceUnits(CompilationUnit unit, string? module)
    {
        foreach (var declaration in unit.Declarations.Children)
        {
            switch (declaration)
            {
                case UnitDeclaration unitDeclaration:
                    yield return new UnitInfo(unitDeclaration.Name, module, false,
                        $"unit {unitDeclaration.Name} of {unitDeclaration.Type}");
                    break;

                case UnitGroupDeclaration group:
                    yield return new UnitInfo(group.Name, module, true,
                        $"unit_group {group.Name} of {group.UnderlyingType}");
                    break;
            }
        }
    }

    private static IEnumerable<UnitInfo> FromAssemblies(IEnumerable<string> assemblies)
    {
        foreach (var path in assemblies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;

            foreach (var unit in ReadAssembly(path))
                yield return unit;
        }
    }

    private static IReadOnlyList<UnitInfo> ReadAssembly(string path)
    {
        DateTime stamp;
        try
        {
            stamp = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception)
        {
            return [];
        }

        if (Cache.TryGetValue(path, out var cached) && cached.Stamp == stamp)
            return cached.Items;

        var items = new List<UnitInfo>();
        try
        {
            var assembly = Assembly.LoadFrom(path);

            foreach (var type in ExportedTypes(assembly))
            {
                if (!type.GetCustomAttributesData().Any(attribute =>
                        attribute.AttributeType.FullName == "Socordia.Core.CompilerService.MeasureAttribute"))
                    continue;

                var name = type.GetField("Name", BindingFlags.Public | BindingFlags.Static)
                    ?.GetRawConstantValue() as string ?? type.Name;

                items.Add(new UnitInfo(name, type.Namespace, false, $"unit {name}"));
            }
        }
        catch (Exception)
        {
            // A library that cannot load contributes no units, but must not stop completion.
        }

        Cache[path] = (stamp, items);
        return items;
    }

    private static IEnumerable<Type> ExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    private static bool IsVisible(string? ns, string? currentModule, IReadOnlySet<string> imports) =>
        string.IsNullOrEmpty(ns) || ns == currentModule || imports.Contains(ns);

    // The kind goes into Detail only: a label detail would be appended to the name without a space, as in `cmunit`.
    private static CompletionItem ToItem(UnitInfo unit) => new()
    {
        Label = unit.Name,
        Kind = unit.IsGroup ? CompletionItemKind.Class : CompletionItemKind.Struct,
        Detail = unit.IsGroup ? "unit_group" : "unit",
        FilterText = unit.Name,
        SortText = unit.Name.ToLowerInvariant(),
        Documentation = new StringOrMarkupContent(new MarkupContent
        {
            Kind = MarkupKind.Markdown,
            Value = $"```scs\n{unit.Declaration}\n```"
                    + (string.IsNullOrEmpty(unit.Namespace) ? string.Empty : $"\n\nModule: `{unit.Namespace}`")
        })
    };
}
