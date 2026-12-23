using Attribute = Socordia.CodeAnalysis.AST.Attribute;
using System.Collections.Concurrent;
using System.Reflection;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// An attribute type that can be written as `@Name`. The label drops the `Attribute` suffix, because the compiler
// appends it again when it resolves the attribute.
public sealed record AttributeInfo(string Label, string? Namespace, AttributeTargets Targets, string FullName);

// Finds attribute types for `@` completion. Attributes are visible like other imported names: from the document's
// own module, the global namespace and every imported namespace. `System` is imported implicitly.
public static class AttributeCatalog
{
    private static readonly Assembly[] CoreAssemblies =
        [typeof(ObsoleteAttribute).Assembly, typeof(List<>).Assembly];

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<AttributeInfo> Items)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<CompletionItem> GetItems(CompilationUnit current, IEnumerable<CompilationUnit> units,
        IEnumerable<string> assemblies, AttributeTargets? target)
    {
        var currentModule = ModuleNames.Of(current);
        var all = units.ToList();
        var imports = ModuleNames.ImportedModules(current, all, assemblies);

        var items = FromSource(current, all, currentModule, imports)
            .Concat(FromCore())
            .Concat(FromAssemblies(assemblies))
            .Where(info => IsVisible(info.Namespace, currentModule, imports))
            .Where(info => Matches(info, target))
            .DistinctBy(info => (info.Label, info.Namespace))
            .OrderBy(info => info.Label, StringComparer.Ordinal)
            .ThenBy(info => info.Namespace, StringComparer.Ordinal)
            .Select(ToItem);

        return items;
    }

    private static IEnumerable<AttributeInfo> FromSource(CompilationUnit current, IEnumerable<CompilationUnit> units,
        string? currentModule, IReadOnlySet<string> imports)
    {
        foreach (var unit in units)
        {
            if (!FunctionCatalog.IsVisible(current, unit, currentModule, imports))
                continue;

            var module = ModuleNames.Of(unit);

            foreach (var type in unit.Declarations.Children.OfType<ClassDeclaration>())
            {
                if (type is StructDeclaration or InterfaceDeclaration)
                    continue;

                if (!IsAttributeClass(type))
                    continue;

                yield return new AttributeInfo(LabelOf(type.Name), module, AttributeTargets.All, type.Name);
            }
        }
    }

    private static IEnumerable<AttributeInfo> FromCore()
    {
        foreach (var info in ReadAssembly("core", () => CoreAssemblies))
            yield return info;
    }

    private static IEnumerable<AttributeInfo> FromAssemblies(IEnumerable<string> assemblies)
    {
        foreach (var path in assemblies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;

            foreach (var info in ReadAssembly(path, () => [Assembly.LoadFrom(path)]))
                yield return info;
        }
    }

    private static IEnumerable<AttributeInfo> ReadAssembly(string key, Func<IEnumerable<Assembly>> load)
    {
        DateTime stamp;
        try
        {
            stamp = key == "core" ? default : File.GetLastWriteTimeUtc(key);
        }
        catch (Exception)
        {
            yield break;
        }

        if (Cache.TryGetValue(key, out var cached) && cached.Stamp == stamp)
        {
            foreach (var info in cached.Items)
                yield return info;

            yield break;
        }

        var items = new List<AttributeInfo>();
        try
        {
            foreach (var assembly in load())
            {
                foreach (var type in ExportedTypes(assembly))
                {
                    if (type.IsAbstract || type.IsInterface || type == typeof(Attribute))
                        continue;

                    if (!typeof(Attribute).IsAssignableFrom(type))
                        continue;

                    var usage = type.GetCustomAttribute<AttributeUsageAttribute>(inherit: true);
                    items.Add(new AttributeInfo(LabelOf(type.Name), type.Namespace,
                        usage?.ValidOn ?? AttributeTargets.All, type.FullName ?? type.Name));
                }
            }
        }
        catch (Exception)
        {
            // A library that cannot load contributes no attributes, but must not stop completion.
        }

        Cache[key] = (stamp, items);

        foreach (var info in items)
            yield return info;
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

    private static bool IsAttributeClass(ClassDeclaration type)
    {
        var baseName = type.BaseType?.ToString();
        if (baseName is "Attribute" or "System.Attribute" ||
            (baseName is not null && baseName.EndsWith(".Attribute", StringComparison.Ordinal)))
            return true;

        return type.Name.EndsWith("Attribute", StringComparison.Ordinal);
    }

    private static bool IsVisible(string? ns, string? currentModule, IReadOnlySet<string> imports) =>
        string.IsNullOrEmpty(ns) || ns == currentModule || imports.Contains(ns);

    private static bool Matches(AttributeInfo info, AttributeTargets? target) =>
        target is null || info.Targets == AttributeTargets.All || info.Targets.HasFlag(target.Value);

    // The compiler appends `Attribute` to an attribute name, so `@Obsolete` is what the user writes.
    private static string LabelOf(string typeName) =>
        typeName.EndsWith("Attribute", StringComparison.Ordinal) && typeName.Length > "Attribute".Length
            ? typeName[..^"Attribute".Length]
            : typeName;

    private static CompletionItem ToItem(AttributeInfo info)
    {
        var value = $"```scs\n@{info.Label}\n```";
        if (!string.IsNullOrEmpty(info.Namespace))
            value += $"\n\nNamespace: `{info.Namespace}`";

        return new CompletionItem
        {
            Label = info.Label,
            Kind = CompletionItemKind.Class,
            Detail = "attribute",
            LabelDetails = new CompletionItemLabelDetails
            {
                Detail = "attribute",
                Description = info.Namespace
            },
            Documentation = new StringOrMarkupContent(new MarkupContent
            {
                Kind = MarkupKind.Markdown,
                Value = value
            })
        };
    }
}
