using System.Reflection;

namespace Socordia.LSP.Core;

// A trie of dot-separated namespace segments, used to suggest the next segment of an import path.
public class NamespaceMap
{
    private readonly Dictionary<string, NamespaceMap> _children = new();

    public static NamespaceMap From(params Assembly[] assemblies)
    {
        var map = new NamespaceMap();

        foreach (var ns in assemblies
                     .SelectMany(a => a.GetTypes())
                     .Where(t => t.IsPublic && !string.IsNullOrEmpty(t.Namespace))
                     .Select(t => t.Namespace!)
                     .Distinct())
        {
            map.Add(ns.Split('.'));
        }

        return map;
    }

    // Returns the names of the segments that follow the given prefix, such as "System" for "System.Coll" prefixes.
    public IEnumerable<string> Resolve(string prefix)
    {
        var node = this;

        foreach (var segment in prefix.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!node._children.TryGetValue(segment, out node!))
            {
                return [];
            }
        }

        return node._children.Keys;
    }

    private void Add(IEnumerable<string> segments)
    {
        var node = this;

        foreach (var segment in segments)
        {
            if (!node._children.TryGetValue(segment, out var child))
            {
                child = new NamespaceMap();
                node._children[segment] = child;
            }

            node = child;
        }
    }
}
