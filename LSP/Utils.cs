using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.Core.CompilerService;
using Socordia.LSP.Core;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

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

    static Utils()
    {
        LibraryIndex.ConfigureBaseLibrary(SocordiaC.LooseProgram.BaseLibraryPath());
    }

    // The namespaces that declare a public type with this simple name, in the core libraries and in the
    // libraries the document's project reaches.
    public static IEnumerable<string> NamespacesDeclaring(string typeName, IEnumerable<string> projectAssemblies) =>
        LibraryIndex.NamespacesDeclaring(typeName, projectAssemblies);

    // The namespaces the core libraries and the project's libraries declare, for import completion.
    public static IEnumerable<string> KnownNamespaces(IEnumerable<string> projectAssemblies) =>
        LibraryIndex.KnownNamespaces(projectAssemblies);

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
    public static bool DeclaresType(string typeName, IEnumerable<string> projectAssemblies) =>
        LibraryIndex.DeclaresType(typeName, projectAssemblies);

    // The public library types with this simple name (the name without an arity suffix).
    public static IReadOnlyList<Type> LibraryTypesNamed(string typeName, IEnumerable<string> projectAssemblies) =>
        LibraryIndex.LibraryTypesNamed(typeName, projectAssemblies);

    // The type a static library function returns, written the way Socordia writes it, for `System.Console::ReadLine()`.
    public static string? StaticReturnType(string qualifiedTypeName, string functionName) =>
        LibraryIndex.StaticReturnType(qualifiedTypeName, functionName);

    public static string? StaticReturnType(string qualifiedTypeName, string functionName,
        IEnumerable<string> projectAssemblies) =>
        LibraryIndex.StaticReturnType(qualifiedTypeName, functionName, projectAssemblies);

    // The type an instance or static library method returns, written the way Socordia writes it.
    public static string? MethodReturnType(string qualifiedTypeName, string methodName, bool isStatic) =>
        LibraryIndex.MethodReturnType(qualifiedTypeName, methodName, isStatic);

    public static string? MethodReturnType(string qualifiedTypeName, string methodName, bool isStatic,
        IEnumerable<string> projectAssemblies) =>
        LibraryIndex.MethodReturnType(qualifiedTypeName, methodName, isStatic, projectAssemblies);

    // The type of a library property or field, written the way Socordia writes it.
    public static string? ValueType(string qualifiedTypeName, string memberName) =>
        LibraryIndex.ValueType(qualifiedTypeName, memberName);

    public static string? ValueType(string qualifiedTypeName, string memberName,
        IEnumerable<string> projectAssemblies) =>
        LibraryIndex.ValueType(qualifiedTypeName, memberName, projectAssemblies);

    // All public library types the index knows, for completion in positions that expect a type name.
    public static IReadOnlyList<Type> KnownLibraryTypes(IEnumerable<string> projectAssemblies) =>
        LibraryIndex.KnownLibraryTypes(projectAssemblies);

    // The public members of that type. Null when no known library declares such a type.
    public static LibraryMembers? MembersOf(string typeName, IEnumerable<string> projectAssemblies)
    {
        var members = LibraryIndex.MembersOf(typeName, projectAssemblies);
        return members is null
            ? null
            : new LibraryMembers(members.InstanceMethods, members.StaticMethods, members.InstanceValues,
                members.StaticValues, members.StaticProperties, members.InstanceProperties);
    }

    // The type names a namespace declares, from the core libraries and the libraries the project reaches. Used to
    // tell whether an import is used through a type or attribute name rather than a free function.
    public static IEnumerable<string> TypeNamesInNamespace(string @namespace, IEnumerable<string> projectAssemblies) =>
        LibraryIndex.TypeNamesInNamespace(@namespace, projectAssemblies);

    public static IEnumerable<CompletionItem> SuggestNamespace(string requestedName,
        IEnumerable<string> projectAssemblies) =>
        NamespaceMapFor(projectAssemblies).Resolve(requestedName)
            .OrderBy(segment => segment, StringComparer.Ordinal)
            .Select(segment => new CompletionItem { Label = segment, Kind = CompletionItemKind.Module });
}