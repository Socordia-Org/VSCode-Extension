using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.Mixins;

namespace Socordia.LSP.Core;

public static class MixinExpansionTraceRenderer
{
    public const string Scheme = "socordia-mixin-trace";

    public static Uri UriOf(string mixin, string document, string? target = null, bool json = false) =>
        new($"{Scheme}:/{Uri.EscapeDataString(mixin)}.trace?doc={Uri.EscapeDataString(document)}&target={Uri.EscapeDataString(target ?? string.Empty)}&format={(json ? "json" : "text")}");

    public static bool TryParse(string uri, out string mixin, out string document, out string? target, out bool json)
    {
        mixin = document = string.Empty; target = null; json = false;
        if (!uri.StartsWith(Scheme + ":/", StringComparison.Ordinal)) return false;
        var query = uri.IndexOf('?');
        if (query < 0) return false;
        var path = uri[(Scheme.Length + 2)..query];
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!path.EndsWith(".trace", StringComparison.Ordinal)) return false;
            var encodedMixin = path[..^6];
            if (!ValidEscape(encodedMixin)) return false;
            mixin = Uri.UnescapeDataString(encodedMixin);
        }
        catch (UriFormatException)
        {
            return false;
        }
        try
        {
            foreach (var part in uri[(query + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pieces = part.Split('=', 2);
                if (!ValidEscape(pieces[0]) || (pieces.Length == 2 && !ValidEscape(pieces[1]))) return false;
                var key = Uri.UnescapeDataString(pieces[0]);
                if (key.Length == 0 || values.ContainsKey(key)) return false;
                values[key] = pieces.Length == 2 ? Uri.UnescapeDataString(pieces[1]) : "";
            }
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (!values.TryGetValue("doc", out var documentValue) || string.IsNullOrEmpty(documentValue) || mixin.Length == 0) return false;
        document = documentValue;
        if (values.TryGetValue("target", out var value) && value.Length > 0) target = value;
        json = values.TryGetValue("format", out var format) && format.Equals("json", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static bool ValidEscape(string value)
    {
        for (var i = 0; i < value.Length; i++)
            if (value[i] == '%' && (i + 2 >= value.Length || !Uri.IsHexDigit(value[i + 1]) || !Uri.IsHexDigit(value[i + 2]))) return false;
        return true;
    }

    public static string? Render(BufferManager buffers, Workspace workspace, string mixin, string document, string? target, bool json)
    {
        if (!Path.IsPathFullyQualified(document)) return null;
        var uri = DocumentUri.FromFileSystemPath(document);
        string? text;
        try
        {
            text = buffers.GetText(uri) ?? (File.Exists(document) ? File.ReadAllText(document) : null);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        if (text is null) return null;
        var (_, expander) = new DocumentParser(buffers, workspace.MacroSourcesFor, workspace.UnitsFor).ParseWithExpansion(document, text);
        var trace = expander.CreateExpansionTrace(Path.GetFileName(document), mixin, target);
        return json ? ExpansionTrace.ToJson(trace) : trace.ToText(verbose: true);
    }
}
