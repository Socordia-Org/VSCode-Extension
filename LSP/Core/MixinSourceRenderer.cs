using System;

namespace Socordia.LSP.Core;

// Renders a mixin of a referenced assembly for the read-only virtual document that goto definition opens when a
// generated member points into it. The text comes from the source stored in the mixin's template, so the spans of the
// library mixin the document was expanded from line up with the document shown to the editor.
public static class MixinSourceRenderer
{
    // The scheme of the virtual documents. The editor asks the client for their text, which asks the server.
    public const string Scheme = "socordia-mixin";

    // The virtual document of a mixin: its name as the path, and the document it was opened from as the query. The
    // server finds the mixin again through that document's project, so no file path is carried in the URI.
    public static Uri UriOf(string name, string document) =>
        new($"{Scheme}:/{Uri.EscapeDataString(name)}.scs?doc={Uri.EscapeDataString(document)}");

    // The name and the originating document of a virtual document, or false for another URI.
    public static bool TryParse(string uri, out string name, out string document)
    {
        name = string.Empty;
        document = string.Empty;

        if (!uri.StartsWith(Scheme + ":/", StringComparison.Ordinal))
            return false;

        var query = uri.IndexOf('?');
        if (query < 0)
            return false;

        var path = uri[(Scheme.Length + 2)..query];
        if (!path.EndsWith(".scs", StringComparison.Ordinal))
            return false;

        name = Uri.UnescapeDataString(path[..^".scs".Length]);

        // The editor encodes the query again when it sends the URI back, so `doc=` arrives as `doc%3D`.
        var value = Uri.UnescapeDataString(uri[(query + 1)..]);
        if (!value.StartsWith("doc=", StringComparison.Ordinal))
            return false;

        document = Uri.UnescapeDataString(value["doc=".Length..]);
        return name.Length > 0 && document.Length > 0;
    }

    // Finds the mixin in the assemblies' templates and returns its source, or null when no assembly declares it.
    public static string? Render(IEnumerable<string> assemblies, string name) =>
        MixinCatalog.FromAssemblies(assemblies)
            .FirstOrDefault(mixin => string.Equals(mixin.Name, name, StringComparison.Ordinal))
            ?.Template?.ToSource();
}
