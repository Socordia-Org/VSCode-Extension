using System.Text.Json.Nodes;

namespace Socordia.DebugAdapter;

// The build writes a source path into the PDB relative to the project folder, such as `program.scs`, but the editor
// sends absolute paths. Breakpoints are only hit when the path matches the PDB, so a breakpoint path that lies in the
// launch folder is rewritten to the relative name.
public static class BreakpointPathMapping
{
    public static void ToPdbPath(JsonObject request, string? launchDirectory)
    {
        if (string.IsNullOrWhiteSpace(launchDirectory))
            return;

        var source = request["arguments"]?["source"] as JsonObject;
        var path = source?["path"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            return;

        var directory = Path.GetFullPath(launchDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        if (full.StartsWith(directory, StringComparison.OrdinalIgnoreCase))
            source!["path"] = full[directory.Length..];
    }

    // The debugger reports the PDB's relative source path in stack frames, breakpoints and loaded sources. The editor
    // cannot open a relative path and falls back to a failing `source` request, so existing files are made absolute.
    // Returns true when the message was changed.
    public static bool ToEditorPath(JsonNode? node, string? launchDirectory)
    {
        if (string.IsNullOrWhiteSpace(launchDirectory))
            return false;

        var changed = false;
        switch (node)
        {
            case JsonObject obj:
                if (obj["source"] is JsonObject source
                    && source["path"] is JsonValue pathValue
                    && pathValue.TryGetValue<string>(out var path)
                    && !string.IsNullOrWhiteSpace(path)
                    && !Path.IsPathRooted(path))
                {
                    try
                    {
                        var full = Path.GetFullPath(Path.Combine(launchDirectory, path));
                        if (File.Exists(full))
                        {
                            source["path"] = full;
                            changed = true;
                        }
                    }
                    catch (Exception)
                    {
                        // An invalid path is left as the debugger reported it.
                    }
                }

                foreach (var property in obj.ToList())
                    changed |= ToEditorPath(property.Value, launchDirectory);
                break;
            case JsonArray array:
                foreach (var item in array)
                    changed |= ToEditorPath(item, launchDirectory);
                break;
        }

        return changed;
    }
}
