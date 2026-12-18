using System.Collections.Concurrent;
using System.Reflection;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// One overload of a type tag as the referenced libraries declare it: the tag name, the base type it accepts, and the
// type parameters a generic overload binds.
public sealed record TagInfo(string Name, string BaseType, IReadOnlyList<string> TypeParameters);

// Type tags come from the TagAttribute on the types a `tag` declaration emitted. At the start of a type all tag names
// are offered; once a tag is written, only the base types that tag accepts are offered.
public static class TagCompletion
{
    private const string AttributeName = "Socordia.Core.CompilerService.TagAttribute";

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<TagInfo> Items)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    // Tags are not types, so they are offered only where a tag can precede the base type, which is where a type name
    // starts: after `:`, `->`, `as`, `of`, `|` or a comma in a type list. The caret must sit at the start of a word.
    public static IEnumerable<CompletionItem> GetItems(IReadOnlyList<TagInfo> tags, IReadOnlyList<string> written)
    {
        // A tag already written: the base type is offered only when that tag names it.
        if (written.Count > 0)
        {
            var applicable = tags.Where(tag => written.Contains(tag.Name)).ToList();
            return applicable.Select(tag => tag.BaseType).Distinct(StringComparer.Ordinal)
                .Select(baseType => new CompletionItem
                {
                    Label = baseType,
                    Kind = CompletionItemKind.TypeParameter,
                    Detail = "base type of " + string.Join(", ", written)
                });
        }

        return tags.Select(tag => tag.Name).Distinct(StringComparer.Ordinal).Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Keyword,
            Detail = "type tag"
        });
    }

    // The tag names written directly before the word being typed, such as `even` and `positive` in `positive even |`.
    // A word counts only when it is a known tag, so a base type or a declared name is never read as a tag.
    public static IReadOnlyList<string> WrittenTags(string text, int offset, IReadOnlyList<TagInfo> known)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var end = caret;
        while (end > 0 && TextSearch.IsIdentifierPart(text[end - 1]))
            end--;

        var written = new List<string>();
        var index = end;
        while (true)
        {
            while (index > 0 && char.IsWhiteSpace(text[index - 1]))
                index--;

            var start = index;
            while (start > 0 && TextSearch.IsIdentifierPart(text[start - 1]))
                start--;

            if (start == index)
                break;

            var word = text[start..index];
            if (!known.Any(tag => tag.Name == word))
                break;

            written.Insert(0, word);
            index = start;
        }

        return written;
    }

    public static IReadOnlyList<TagInfo> AllTags(IEnumerable<string> assemblies)
    {
        var result = new List<TagInfo>();
        foreach (var path in assemblies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(path))
                result.AddRange(ReadAssembly(path));
        }

        return result;
    }

    private static IReadOnlyList<TagInfo> ReadAssembly(string path)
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

        var items = new List<TagInfo>();
        try
        {
            var assembly = Assembly.LoadFrom(path);

            foreach (var type in ExportedTypes(assembly))
            {
                foreach (var data in type.GetCustomAttributesData())
                {
                    if (data.AttributeType.FullName != AttributeName || data.ConstructorArguments.Count < 4
                        || data.ConstructorArguments[0].Value is not string name
                        || data.ConstructorArguments[1].Value is not string baseType
                        || data.ConstructorArguments[3].Value is not string typeParameters)
                        continue;

                    var parameters = typeParameters.Split(',',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    items.Add(new TagInfo(name, baseType, parameters));
                }
            }
        }
        catch (Exception)
        {
            // A library that cannot load contributes no tags, but must not stop completion.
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
