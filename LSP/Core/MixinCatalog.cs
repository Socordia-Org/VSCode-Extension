using System.Collections.Concurrent;
using System.Reflection;
using Socordia.Core.CompilerService;
using Socordia.Core.CompilerService.Templates;

namespace Socordia.LSP.Core;

// A mixin a referenced library declares. The compiler gives every mixin declaration a type of its own and marks it
// with MixinAttribute, so the mixin is found without the declaration's source, which the expansion removed. The type's
// `Describe` method returns the template the editor shows and applies.
public sealed record LibraryMixin(string Name, string? Namespace, MixinKinds Kinds, MixinTemplate? Template);

// Reads the mixins of the project's libraries. The template is read by calling the method the compiler wrote, so a
// library's mixin is known to the editor exactly as the build knows it.
public static class MixinCatalog
{
    private const string AttributeName = "Socordia.Core.CompilerService.MixinAttribute";

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<LibraryMixin> Items)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<LibraryMixin> FromAssemblies(IEnumerable<string> assemblyPaths)
    {
        foreach (var path in assemblyPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
                continue;

            foreach (var mixin in ReadAssembly(path))
                yield return mixin;
        }
    }

    private static IReadOnlyList<LibraryMixin> ReadAssembly(string path)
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

        var items = new List<LibraryMixin>();
        try
        {
            var assembly = Assembly.LoadFrom(path);

            foreach (var type in ExportedTypes(assembly))
            {
                var attribute = type.GetCustomAttributesData()
                    .FirstOrDefault(data => data.AttributeType.FullName == AttributeName);

                if (attribute is null)
                    continue;

                var kinds = attribute.ConstructorArguments.Count > 0 &&
                            attribute.ConstructorArguments[0].Value is int value
                    ? (MixinKinds)value
                    : MixinKinds.Any;

                // A mixin is written by the name its template gives, which can differ from the name of its type. A library
                // built without a template has only the type's name to go by.
                var template = TemplateOf(type);
                var name = template?.Name ?? type.Name;

                items.Add(new LibraryMixin(name, type.Namespace, kinds, template));
            }
        }
        catch (Exception)
        {
            // A library that cannot load contributes no mixins, but must not stop completion.
        }

        Cache[path] = (stamp, items);

        return items;
    }

    // The template a mixin's type carries. A library built by an older compiler has none, and one whose template cannot
    // be read leaves the mixin without it.
    private static MixinTemplate? TemplateOf(Type type)
    {
        try
        {
            return type.GetMethod("Describe", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null)
                ?.Invoke(null, null) as MixinTemplate;
        }
        catch (Exception)
        {
            return null;
        }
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
}