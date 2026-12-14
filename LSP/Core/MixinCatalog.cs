using System.Collections.Concurrent;
using System.Reflection;
using Socordia.Core.CompilerService;

namespace Socordia.LSP.Core;

// A mixin a referenced library declares. The compiler gives every mixin declaration a type of its own and marks it
// with MixinAttribute, so the mixin is found without the declaration's source, which the expansion removed.
public sealed record LibraryMixin(string Name, string? Namespace, MixinKinds Kinds);

// Reads the mixins of the project's libraries. Only metadata is read, so no code from a library runs.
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
            foreach (var type in ExportedTypes(Assembly.LoadFrom(path)))
            {
                var attribute = type.GetCustomAttributesData()
                    .FirstOrDefault(data => data.AttributeType.FullName == AttributeName);

                if (attribute is null)
                    continue;

                // The argument is the flags value as an integer, because reading the attribute runs no code of the
                // library. A mixin without a `for` clause fits every kind and carries the value of Any.
                var kinds = attribute.ConstructorArguments.Count > 0 &&
                            attribute.ConstructorArguments[0].Value is int value
                    ? (MixinKinds)value
                    : MixinKinds.Any;

                items.Add(new LibraryMixin(type.Name, type.Namespace, kinds));
            }
        }
        catch (Exception)
        {
            // A library that cannot load contributes no mixins, but must not stop completion.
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

}
