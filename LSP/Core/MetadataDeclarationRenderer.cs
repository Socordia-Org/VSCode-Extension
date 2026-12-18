using System.Reflection;
using System.Text;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Renders a type of a referenced assembly as Socordia declarations without bodies, for the read-only document that
// goto definition opens when the type has no source in the workspace.
public static class MetadataDeclarationRenderer
{
    // The scheme of the virtual documents. The editor asks the client for their text, which asks the server.
    public const string Scheme = "socordia-metadata";

    // The virtual document of a type: its full name as the path, and the document it was opened from as the query. The
    // server finds the assemblies again through that document's project, so no file path is carried in the URI.
    public static Uri UriOf(string fullName, string document) =>
        new($"{Scheme}:/{Uri.EscapeDataString(fullName)}.scs?doc={Uri.EscapeDataString(document)}");

    // The full name and the originating document of a virtual document, or false for another URI.
    public static bool TryParse(string uri, out string fullName, out string document)
    {
        fullName = string.Empty;
        document = string.Empty;

        if (!uri.StartsWith(Scheme + ":/", StringComparison.Ordinal))
            return false;

        var query = uri.IndexOf('?');
        if (query < 0)
            return false;

        var path = uri[(Scheme.Length + 2)..query];
        if (!path.EndsWith(".scs", StringComparison.Ordinal))
            return false;

        fullName = Uri.UnescapeDataString(path[..^".scs".Length]);

        // The editor encodes the query again when it sends the URI back, so `doc=` arrives as `doc%3D`.
        var value = Uri.UnescapeDataString(uri[(query + 1)..]);
        if (!value.StartsWith("doc=", StringComparison.Ordinal))
            return false;

        document = Uri.UnescapeDataString(value["doc=".Length..]);
        return fullName.Length > 0 && document.Length > 0;
    }

    // Finds the type in the assemblies and renders it, or returns null when no assembly declares it.
    public static string? Render(IEnumerable<string> assemblies, string fullName)
    {
        var paths = assemblies.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using var context = NewContext(paths);

        foreach (var path in paths)
        {
            var type = TryFind(context, path, fullName);
            if (type is not null)
                return Render(type, DecompiledBodies.Of(path, fullName));
        }

        return null;
    }

    // The type a simple name refers to among the referenced assemblies. A type in a module the documents import wins
    // over a type of the same name elsewhere.
    public static string? FindFullName(IEnumerable<string> assemblies, string simpleName,
        IEnumerable<CompilationUnit> documents)
    {
        var all = documents.ToList();
        var imported = all.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : ModuleNames.ImportedModules(all[0], all).ToHashSet(StringComparer.Ordinal);
        string? fallback = null;
        var paths = assemblies.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using var context = NewContext(paths);

        foreach (var path in paths)
        {
            foreach (var type in ExportedTypes(context, path))
            {
                if (type.Name.Split('`')[0] != simpleName || type.FullName is null)
                    continue;

                if (imported.Contains(type.Namespace ?? string.Empty))
                    return type.FullName;

                fallback ??= type.FullName;
            }
        }

        return fallback;
    }

    // The context reads the assemblies without loading them into the server. The framework's reference assemblies
    // resolve the types they use, such as System.Runtime, which the server already has loaded under the same name.
    private static MetadataLoadContext NewContext(IEnumerable<string> paths) =>
        new(new PathAssemblyResolver(paths.Concat(FrameworkReferences.Assembly)
            .Distinct(StringComparer.OrdinalIgnoreCase)), "System.Runtime");

    private static IEnumerable<Type> ExportedTypes(MetadataLoadContext context, string path)
    {
        try
        {
            return context.LoadFromAssemblyPath(path).GetExportedTypes();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static Type? TryFind(MetadataLoadContext context, string path, string fullName)
    {
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            return assembly.GetType(fullName, throwOnError: false)
                   ?? assembly.GetExportedTypes().FirstOrDefault(type => type.FullName == fullName);
        }
        catch (Exception)
        {
            // An assembly that cannot be loaded declares nothing, but must not stop the lookup of the others.
            return null;
        }
    }

    // The declarations of a type. A member with a decompiled body gets its translated statements, any other member an
    // empty body.
    public static string Render(Type type, IReadOnlyDictionary<string, IReadOnlyList<string>> bodies)
    {
        var builder = new StringBuilder();

        var module = type.Namespace ?? string.Empty;
        if (module.Length > 0)
            builder.Append("module ").Append(module).Append(";\n\n");

        var header = TypeHeader(type);
        builder.Append(header).Append("\n{\n");

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (!field.IsPublic && !field.IsFamily)
                continue;

            if (field.Name.Contains('<'))
                continue;

            builder.Append("    ")
                .Append(field.IsStatic ? "static " : string.Empty)
                .Append("let ")
                .Append(field.Name)
                .Append(": ")
                .Append(SocordiaTypeName(field.FieldType))
                .Append(";\n");
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            // The accessors are written in braces, as the grammar of a property needs them: `get;` and `set;` without a body.
            var accessors = (property.GetMethod is not null ? "get; " : string.Empty)
                            + (property.SetMethod is not null ? "set; " : string.Empty);

            builder.Append("    ")
                .Append(property.GetMethod?.IsStatic == true ? "static " : string.Empty)
                .Append("prop ")
                .Append(property.Name)
                .Append(": ")
                .Append(SocordiaTypeName(property.PropertyType))
                .Append(" { ")
                .Append(accessors)
                .Append("}\n");
        }

        foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
        {
            builder.Append("    ")
                .Append("constructor(")
                .Append(ParameterList(constructor.GetParameters()))
                .Append(") ")
                .Append(BodyOf(bodies, type.Name.Split('`')[0]))
                .Append('\n');
        }

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (method.IsSpecialName || method.Name.StartsWith('<'))
                continue;

            builder.Append("    ")
                .Append(method.IsStatic ? "static " : string.Empty)
                .Append("func ")
                .Append(method.Name)
                .Append(GenericParameters(method))
                .Append('(')
                .Append(ParameterList(method.GetParameters()))
                .Append(')');

            if (method.ReturnType != typeof(void))
                builder.Append(" -> ").Append(SocordiaTypeName(method.ReturnType));

            // A function needs a body in the grammar, so a member without a decompiled body carries an empty one.
            builder.Append(' ').Append(BodyOf(bodies, method.Name)).Append('\n');
        }

        builder.Append("}\n");
        return builder.ToString();
    }

    // The Socordia block of a member: its translated statements between braces, or an empty block when none was read.
    private static string BodyOf(IReadOnlyDictionary<string, IReadOnlyList<string>> bodies, string name)
    {
        if (!bodies.TryGetValue(name, out var lines) || lines.Count == 0)
            return "{ }";

        return "{\n" + BodyTranslator.Translate(lines, "        ") + "\n    }";
    }

    // `class Cache<K, V>`: the kind and the name, with the type parameters of the definition.
    private static string TypeHeader(Type type)
    {
        var kind = type.IsValueType ? "struct" : type.IsInterface ? "interface" : "class";
        var name = type.Name is var raw && raw.IndexOf('`') is var tick and > 0 ? raw[..tick] : raw;
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var parameters = definition.IsGenericTypeDefinition
            ? string.Join(", ", definition.GetGenericArguments().Select(argument => argument.Name))
            : string.Empty;

        return parameters.Length == 0 ? $"{kind} {name}" : $"{kind} {name}<{parameters}>";
    }

    private static string GenericParameters(MethodInfo method) =>
        method.IsGenericMethodDefinition
            ? "<" + string.Join(", ", method.GetGenericArguments().Select(argument => argument.Name)) + ">"
            : string.Empty;

    private static string ParameterList(ParameterInfo[] parameters) =>
        string.Join(", ", parameters.Select((parameter, index) =>
        {
            var prefix = parameter.ParameterType.IsByRef
                ? parameter.IsOut ? "out " : "ref "
                : string.Empty;
            var name = parameter.Name ?? "arg" + (index + 1);
            return $"{prefix}{name}: {SocordiaTypeName(parameter.ParameterType)}";
        }));

    // The Socordia spelling of a type: the primitive names, and the name of any other type without its namespace.
    private static string SocordiaTypeName(Type type)
    {
        if (type.IsByRef)
            return SocordiaTypeName(type.GetElementType()!);

        if (type.IsArray)
            return SocordiaTypeName(type.GetElementType()!) + "[]";

        return type.FullName switch
        {
            "System.Void" => "none",
            "System.Boolean" => "bool",
            "System.Byte" => "u8",
            "System.SByte" => "i8",
            "System.Int16" => "i16",
            "System.UInt16" => "u16",
            "System.Int32" => "i32",
            "System.UInt32" => "u32",
            "System.Int64" => "i64",
            "System.UInt64" => "u64",
            "System.Single" => "f32",
            "System.Double" => "f64",
            "System.Char" => "char",
            "System.String" => "string",
            "System.Object" => "obj",
            _ => type.Name is var raw && raw.IndexOf('`') is var tick and > 0 ? raw[..tick] : raw
        };
    }
}
