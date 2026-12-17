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
}
