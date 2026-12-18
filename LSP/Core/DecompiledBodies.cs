using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using System.Reflection.Metadata;

namespace Socordia.LSP.Core;

// The C# body lines of the methods and constructors of a type, read from the assembly with the decompiler. A member
// is keyed by its name, so an overload shares one entry; the overload is then the first one decompiled.
public static class DecompiledBodies
{
    // The decompiled body lines of every method and constructor of the type, keyed by member name. An assembly that
    // cannot be decompiled yields no bodies, so the declarations fall back to empty bodies.
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Of(string assemblyPath, string fullName)
    {
        var bodies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        try
        {
            var decompiler = new CSharpDecompiler(assemblyPath, new DecompilerSettings());
            var type = decompiler.TypeSystem.MainModule.TypeDefinitions
                .FirstOrDefault(candidate => candidate.ReflectionName == fullName);
            if (type is null)
                return bodies;

            var text = decompiler.DecompileTypesAsString(new[] { (TypeDefinitionHandle)type.MetadataToken });
            foreach (var (name, lines) in MemberBodies(text))
                bodies.TryAdd(name, lines);
        }
        catch (Exception)
        {
            // A body that cannot be read leaves the declaration with its empty body, as in the first stage.
        }

        return bodies;
    }

    // Splits the decompiled type into its members: the lines between the braces of each method or constructor, keyed
    // by the name the signature gives. Nested braces are kept, so a loop or an if stays in its body.
    private static IEnumerable<(string Name, IReadOnlyList<string> Lines)> MemberBodies(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        string? current = null;
        var body = new List<string>();
        var depth = 0;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (current is null)
            {
                var name = MemberNameOf(trimmed);
                if (name is not null && !trimmed.EndsWith(';'))
                {
                    current = name;
                    body = [];
                    depth = 0;
                }

                continue;
            }

            if (trimmed == "{" && depth == 0)
                continue;

            if (trimmed == "}" && depth == 0)
            {
                yield return (current, body);
                current = null;
                continue;
            }

            depth += trimmed.Count(character => character == '{') - trimmed.Count(character => character == '}');
            body.Add(trimmed);
        }
    }

    // The name of a method or constructor signature, such as `Pick` or `RenderedShape`, or null for any other line.
    private static string? MemberNameOf(string line)
    {
        var open = line.IndexOf('(');
        if (open <= 0 || line.StartsWith("//") || line.Contains('='))
            return null;

        var head = line[..open].Trim();
        var parts = head.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;

        // A type declaration such as `class Box<T>(int size)` is not a member, and neither is a control statement.
        if (parts.Any(part => part is "class" or "struct" or "interface" or "record" or "enum")
            || parts[0] is "if" or "while" or "for" or "foreach" or "switch" or "using" or "return" or "else")
            return null;

        var name = parts[^1];
        var generic = name.IndexOf('<');
        return generic > 0 ? name[..generic] : name;
    }
}
