using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.Core.CompilerService;
using Socordia.LSP.Core;
using System.Reflection;

namespace Socordia.LSP;

public static class Utils
{
    public static IEnumerable<CompletionItem> SuggestPrimitiveTypenames()
    {
        yield return new CompletionItem { Label = "i8", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u8", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i16", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u16", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i32", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u32", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "i64", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "u64", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "f16", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "f32", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "f64", Kind = CompletionItemKind.TypeParameter };

        yield return new CompletionItem { Label = "char", Kind = CompletionItemKind.TypeParameter };
        yield return new CompletionItem { Label = "string", Kind = CompletionItemKind.TypeParameter };
    }

    // The namespaces of the core libraries and of the project as a trie, so an import path can suggest its next
    // segment. The assemblies do not change while the server runs, so the map is built once per set.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, NamespaceMap> NamespaceMaps =
        new(StringComparer.Ordinal);

    private static NamespaceMap NamespaceMapFor(IEnumerable<string> projectAssemblies)
    {
        var paths = projectAssemblies.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return NamespaceMaps.GetOrAdd(string.Join('|', paths), _ => NamespaceMap.From(KnownNamespaces(paths)));
    }

    // Maps a simple type name to the namespaces that declare it. Built once per assembly set, then reused.
    private static readonly Dictionary<string, HashSet<string>> TypeNamespaces = new(StringComparer.Ordinal);

    // The type names each namespace declares, with the `Attribute` suffix also indexed without it, so `@Obsolete`
    // counts as a use of the namespace that declares `ObsoleteAttribute`.
    private static readonly Dictionary<string, HashSet<string>> NamespaceTypeNames = new(StringComparer.Ordinal);
    private static readonly HashSet<string> IndexedAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object IndexLock = new();

    // The namespaces that declare a public type with this simple name, in the core libraries and in the
    // libraries the document's project reaches. Only assemblies not yet indexed are read.
    public static IEnumerable<string> NamespacesDeclaring(string typeName, IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            if (IndexedAssemblies.Count == 0)
                IndexCoreAssemblies();

            foreach (var path in projectAssemblies)
                IndexAssembly(path);

            return TypeNamespaces.TryGetValue(typeName, out var found) ? found.ToList() : [];
        }
    }

    // Registers the index with the shared module rules. Done in the static constructor, so every path that reads the
    // namespaces of a library - the server, the tests and the analyzers alike - sees the same index.
    // The namespaces the core libraries and the project's libraries declare, for import completion. The index is
    // shared with the type-name lookup, so each assembly is read only once.
    public static IEnumerable<string> KnownNamespaces(IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            if (IndexedAssemblies.Count == 0)
                IndexCoreAssemblies();

            foreach (var path in projectAssemblies)
                IndexAssembly(path);

            return NamespaceTypeNames.Keys.ToList();
        }
    }

    private static void IndexCoreAssemblies()
    {
        // Console, Path and File live outside CoreLib, so their assemblies are listed with it.
        foreach (var assembly in new[]
                 {
                     typeof(int).Assembly, typeof(MacroLibAttribute).Assembly, typeof(List<>).Assembly,
                     typeof(Console).Assembly, typeof(System.IO.File).Assembly
                 }.DistinctBy(candidate => candidate.FullName))
        {
            IndexedAssemblies.Add(assembly.FullName ?? assembly.GetName().Name!);
            IndexLoaded(assembly);
        }

        // The base library is available to every document without a reference, so its types and members are part of
        // the index even when no project assembly is passed.
        var baseLibrary = SocordiaC.LooseProgram.BaseLibraryPath();
        if (File.Exists(baseLibrary))
            IndexAssembly(baseLibrary);
    }

    private static void IndexAssembly(string path)
    {
        if (!IndexedAssemblies.Add(path))
            return;

        try
        {
            IndexLoaded(System.Reflection.Assembly.LoadFrom(path));
        }
        catch (Exception)
        {
            // A library that does not load contributes no names, but must not stop the lookup.
        }
    }

    private static void IndexLoaded(System.Reflection.Assembly assembly)
    {
        foreach (var type in assembly.GetExportedTypes())
        {
            if (type.Namespace is null)
                continue;

            // Generic types carry an arity suffix, such as List`1. The lookup uses the name without it.
            var name = type.Name.Split('`')[0];
            if (!TypeNamespaces.TryGetValue(name, out var namespaces))
                TypeNamespaces[name] = namespaces = new HashSet<string>(StringComparer.Ordinal);
            namespaces.Add(type.Namespace);

            if (!NamespaceTypeNames.TryGetValue(type.Namespace, out var typeNames))
                NamespaceTypeNames[type.Namespace] = typeNames = new HashSet<string>(StringComparer.Ordinal);

            typeNames.Add(name);
            if (name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > "Attribute".Length)
                typeNames.Add(name[..^"Attribute".Length]);

            if (!TypesByName.TryGetValue(name, out var types))
                TypesByName[name] = types = [];
            types.Add(type);
        }
    }

    // The public types a simple name stands for. A name can belong to more than one library, so all of them are kept;
    // the editor only asks whether the name exists and which members it has.
    private static readonly Dictionary<string, List<Type>> TypesByName = new(StringComparer.Ordinal);

    private static readonly Dictionary<Type, LibraryMembers> MembersByType = new();

    // The members of a library type: what a call can name on an instance and on the type itself, and the values - the
    // properties and fields - that a source reads there.
    public sealed record LibraryMembers(
        IReadOnlySet<string> InstanceMethods,
        IReadOnlySet<string> StaticMethods,
        IReadOnlySet<string> InstanceValues,
        IReadOnlySet<string> StaticValues,
        IReadOnlySet<string>? StaticProperties = null,
        IReadOnlySet<string>? InstanceProperties = null);

    // True when the core libraries or the libraries of the project declare a public type with that simple name.
    public static bool DeclaresType(string typeName, IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            EnsureIndexed(projectAssemblies);

            return TypesByName.ContainsKey(typeName);
        }
    }

    // The public library types with this simple name (the name without an arity suffix).
    public static IReadOnlyList<Type> LibraryTypesNamed(string typeName, IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            EnsureIndexed(projectAssemblies);

            return TypesByName.TryGetValue(ClrTypeName(typeName), out var types) ? [.. types] : [];
        }
    }

    // The CLR name a Socordia type name stands for: `string` is `String`, `i32` is `Int32`.
    private static string ClrTypeName(string typeName) => typeName switch
    {
        "string" => "String",
        "bool" => "Boolean",
        "char" => "Char",
        "u8" => "Byte",
        "i8" => "SByte",
        "i16" => "Int16",
        "u16" => "UInt16",
        "i32" => "Int32",
        "u32" => "UInt32",
        "i64" => "Int64",
        "u64" => "UInt64",
        "f16" => "Half",
        "f32" => "Single",
        "f64" => "Double",
        "obj" => "Object",
        _ => typeName
    };

    // The type a static library function returns, written the way Socordia writes it, for `System.Console::ReadLine()`.
    // Overloads that return different types give no answer, because the call decides which one runs.
    public static string? StaticReturnType(string qualifiedTypeName, string functionName) =>
        MethodReturnType(qualifiedTypeName, functionName, isStatic: true);

    // The type an instance or static library method returns, written the way Socordia writes it.
    public static string? MethodReturnType(string qualifiedTypeName, string methodName, bool isStatic)
    {
        var lastDot = qualifiedTypeName.LastIndexOf('.');
        var simple = lastDot < 0 ? qualifiedTypeName : qualifiedTypeName[(lastDot + 1)..];
        var @namespace = lastDot < 0 ? null : qualifiedTypeName[..lastDot];
        var flags = BindingFlags.Public | (isStatic ? BindingFlags.Static : BindingFlags.Instance);

        var returnTypes = LibraryTypesNamed(simple, [])
            .Where(type => @namespace is null || type.Namespace == @namespace)
            .SelectMany(type => type.GetMethods(flags))
            .Where(method => method.Name == methodName)
            .Select(method => method.ReturnType)
            .Distinct()
            .ToList();

        return returnTypes.Count == 1 ? SocordiaTypeName(returnTypes[0]) : null;
    }

    // The type of a library property or field, written the way Socordia writes it. Null when the name is unknown or
    // belongs to several members with different types.
    public static string? ValueType(string qualifiedTypeName, string memberName)
    {
        var lastDot = qualifiedTypeName.LastIndexOf('.');
        var simple = lastDot < 0 ? qualifiedTypeName : qualifiedTypeName[(lastDot + 1)..];
        var @namespace = lastDot < 0 ? null : qualifiedTypeName[..lastDot];
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        var types = LibraryTypesNamed(simple, [])
            .Where(type => @namespace is null || type.Namespace == @namespace)
            .SelectMany(type => type.GetProperties(flags).Where(property => property.Name == memberName)
                .Select(property => property.PropertyType)
                .Concat(type.GetFields(flags).Where(field => field.Name == memberName)
                    .Select(field => field.FieldType)))
            .Distinct()
            .ToList();

        return types.Count == 1 ? SocordiaTypeName(types[0]) : null;
    }

    private static string? SocordiaTypeName(Type type)
    {
        if (type == typeof(void))
            return null;

        return type switch
        {
            _ when type == typeof(string) => "string",
            _ when type == typeof(bool) => "bool",
            _ when type == typeof(char) => "char",
            _ when type == typeof(byte) => "u8",
            _ when type == typeof(sbyte) => "i8",
            _ when type == typeof(short) => "i16",
            _ when type == typeof(ushort) => "u16",
            _ when type == typeof(int) => "i32",
            _ when type == typeof(uint) => "u32",
            _ when type == typeof(long) => "i64",
            _ when type == typeof(ulong) => "u64",
            _ when type == typeof(float) => "f32",
            _ when type == typeof(double) => "f64",
            _ when type.IsGenericType || type.IsArray || type.IsByRef || type.IsPointer => null,
            _ => type.FullName
        };
    }

    // All public library types the index knows, for completion in positions that expect a type name.
    public static IReadOnlyList<Type> KnownLibraryTypes(IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            EnsureIndexed(projectAssemblies);

            return [.. TypesByName.Values.SelectMany(types => types)];
        }
    }

    // The public members of that type. Null when no known library declares such a type.
    public static LibraryMembers? MembersOf(string typeName, IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            EnsureIndexed(projectAssemblies);

            if (!TypesByName.TryGetValue(ClrTypeName(typeName), out var types) || types.Count == 0)
                return null;

            // Several libraries can declare a type with the same simple name, and an internal type of the runtime may be
            // indexed first. The public type of a namespace the user can name is the one whose members are offered.
            var chosen = types.FirstOrDefault(type => type.IsPublic && type.Namespace?.StartsWith("Internal", StringComparison.Ordinal) != true)
                         ?? types[0];

            return MembersOfType(chosen);
        }
    }

    private static void EnsureIndexed(IEnumerable<string> projectAssemblies)
    {
        if (IndexedAssemblies.Count == 0)
            IndexCoreAssemblies();

        foreach (var path in projectAssemblies)
            IndexAssembly(path);
    }

    private static LibraryMembers MembersOfType(Type type)
    {
        if (MembersByType.TryGetValue(type, out var known))
            return known;

        HashSet<string> instanceMethods = new(StringComparer.Ordinal);
        HashSet<string> staticMethods = new(StringComparer.Ordinal);
        HashSet<string> instanceValues = new(StringComparer.Ordinal);
        HashSet<string> staticValues = new(StringComparer.Ordinal);

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            // Property accessors are called `get_Length`; the source writes the property and no call.
            if (method.IsSpecialName)
                continue;

            (method.IsStatic ? staticMethods : instanceMethods).Add(method.Name);
        }

        HashSet<string> staticProperties = new(StringComparer.Ordinal);
        HashSet<string> instanceProperties = new(StringComparer.Ordinal);

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            var isStatic = property.GetMethod?.IsStatic ?? property.SetMethod?.IsStatic ?? false;
            (isStatic ? staticValues : instanceValues).Add(property.Name);

            (isStatic ? staticProperties : instanceProperties).Add(property.Name);
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            (field.IsStatic ? staticValues : instanceValues).Add(field.Name);
        }

        MembersByType[type] = known = new LibraryMembers(instanceMethods, staticMethods, instanceValues, staticValues,
            staticProperties, instanceProperties);

        return known;
    }

    // The type names a namespace declares, from the core libraries and the libraries the project reaches. Used to
    // tell whether an import is used through a type or attribute name rather than a free function.
    public static IEnumerable<string> TypeNamesInNamespace(string @namespace, IEnumerable<string> projectAssemblies)
    {
        lock (IndexLock)
        {
            if (IndexedAssemblies.Count == 0)
                IndexCoreAssemblies();

            foreach (var path in projectAssemblies)
                IndexAssembly(path);

            return NamespaceTypeNames.TryGetValue(@namespace, out var names) ? names.ToList() : [];
        }
    }

    public static IEnumerable<CompletionItem> SuggestNamespace(string requestedName,
        IEnumerable<string> projectAssemblies) =>
        NamespaceMapFor(projectAssemblies).Resolve(requestedName)
            .OrderBy(segment => segment, StringComparer.Ordinal)
            .Select(segment => new CompletionItem { Label = segment, Kind = CompletionItemKind.Module });
}