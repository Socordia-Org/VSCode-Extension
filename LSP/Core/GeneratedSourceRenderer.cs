using System.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Renders the code the mixins of a document generated for a type, as the text of a read-only preview document.
public static class GeneratedSourceRenderer
{
    public const string Scheme = "socordia-generated";

    // The virtual document of a target's generated code: the target as the path, and the document it was generated
    // from as the query, the same way the library mixin documents carry their origin.
    public static Uri UriOf(string target, string document) =>
        new($"{Scheme}:/{Uri.EscapeDataString(target)}.scs?doc={Uri.EscapeDataString(document)}");

    public static bool TryParse(string uri, out string target, out string document)
    {
        target = string.Empty;
        document = string.Empty;

        if (!uri.StartsWith(Scheme + ":/", StringComparison.Ordinal))
            return false;

        var query = uri.IndexOf('?');
        if (query < 0)
            return false;

        var path = uri[(Scheme.Length + 2)..query];
        if (!path.EndsWith(".scs", StringComparison.Ordinal))
            return false;

        target = Uri.UnescapeDataString(path[..^".scs".Length]);

        // The editor encodes the query again when it sends the URI back, so `doc=` arrives as `doc%3D`.
        var value = Uri.UnescapeDataString(uri[(query + 1)..]);
        if (!value.StartsWith("doc=", StringComparison.Ordinal))
            return false;

        document = Uri.UnescapeDataString(value["doc=".Length..]);
        return target.Length > 0 && document.Length > 0;
    }

    // Runs the expansion of the document again and writes the rendered source of each mixin applied to the target.
    // The buffer holds the editor's current text, so unsaved edits are included; the file is only a fallback.
    public static string? Render(BufferManager bufferManager, Workspace workspace, string target, string document)
    {
        var documentUri = DocumentUri.FromFileSystemPath(document);
        var text = bufferManager.GetText(documentUri);

        if (text is null)
        {
            if (!File.Exists(document))
                return null;

            text = File.ReadAllText(document);
        }

        var (_, mixins) = new DocumentParser(bufferManager, workspace.MacroSourcesFor, workspace.UnitsFor)
            .ParseWithExpansion(document, text);

        var sources = mixins.GeneratedSources.Where(source => source.Target == target).ToList();

        // An `implement Shop.Point includes X;` block names the type with its path, while the expansion records the
        // simple name the generated code uses, so the last segment finds the target when the whole name misses.
        if (sources.Count == 0)
        {
            var lastSegment = NameText.LastSegment(target);
            sources = mixins.GeneratedSources.Where(source => source.Target == lastSegment).ToList();
        }

        var preview = new StringBuilder();
        preview.Append("// Generated code for ").AppendLine(target);

        foreach (var source in sources)
        {
            preview.AppendLine();
            preview.Append("// from mixin ").AppendLine(source.Mixin);
            preview.AppendLine(BodyOf(source.Source));
        }

        if (sources.Count == 0)
        {
            preview.AppendLine();
            preview.AppendLine("// No mixin generated code for this target.");
        }

        return preview.ToString();
    }

    // The rendered source is a full mixin declaration; its body is the attributes, interfaces and members the target
    // receives, which is the part worth showing.
    private static string BodyOf(string source)
    {
        var open = source.IndexOf('{');
        var close = source.LastIndexOf('}');

        if (open < 0 || close <= open)
            return source.Trim();

        var lines = source[(open + 1)..close].Replace("\r\n", "\n").Split('\n')
            .Select(line => line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line)
            .ToList();

        while (lines.Count > 0 && lines[0].Trim().Length == 0)
            lines.RemoveAt(0);

        while (lines.Count > 0 && lines[^1].Trim().Length == 0)
            lines.RemoveAt(lines.Count - 1);

        return string.Join("\n", lines);
    }
}
