using System.Collections.Concurrent;
using System.Xml;

namespace Socordia.LSP.Core;

// The summaries a referenced assembly documents in its XML file, written next to it as the compiler does. The file is
// read once per assembly, and reading it again when it changes.
public static class LibraryDocumentation
{
    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyDictionary<string, string> Summaries)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    // The summary of a type in its assembly, or null when the assembly has no XML file or no summary for the type.
    public static string? SummaryOf(Type type)
    {
        var assemblyPath = type.Assembly.Location;
        if (string.IsNullOrEmpty(assemblyPath))
            return null;

        var summaries = SummariesOf(Path.ChangeExtension(assemblyPath, ".xml"));
        return summaries.TryGetValue(TypeId(type), out var summary) ? summary : null;
    }

    // The member id of a type as the XML file names it: `T:` with the full name. A generic type drops its arity.
    public static string TypeId(Type type)
    {
        var name = type.FullName ?? type.Name;
        var arity = name.IndexOf('`');
        return "T:" + (arity >= 0 ? name[..arity] : name);
    }

    private static IReadOnlyDictionary<string, string> SummariesOf(string xmlPath)
    {
        if (!File.Exists(xmlPath))
            return EmptySummaries;

        var stamp = File.GetLastWriteTimeUtc(xmlPath);
        if (Cache.TryGetValue(xmlPath, out var cached) && cached.Stamp == stamp)
            return cached.Summaries;

        var summaries = Read(xmlPath);
        Cache[xmlPath] = (stamp, summaries);
        return summaries;
    }

    private static IReadOnlyDictionary<string, string> Read(string xmlPath)
    {
        try
        {
            var document = new XmlDocument();
            document.Load(xmlPath);

            var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XmlElement member in document.SelectNodes("//member")!.OfType<XmlElement>())
            {
                var name = member.GetAttribute("name");
                var summary = member.SelectSingleNode("summary")?.InnerText.Trim();
                if (name.Length > 0 && !string.IsNullOrEmpty(summary))
                    summaries[name] = summary;
            }

            return summaries;
        }
        catch (XmlException)
        {
            // A damaged documentation file must not break hover, so the type simply has no summary.
            return EmptySummaries;
        }
    }

    private static readonly IReadOnlyDictionary<string, string> EmptySummaries =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
