namespace Socordia.LSP.Configuration;

// Writes the severity of one rule into an .editorconfig. The section it writes is the one the formatter and the analyzers
// read for .scs files.
public static class EditorConfigWriter
{
    public const string Section = "[*.scs]";

    // The .editorconfig that applies to a document: the nearest one up the folder tree, or null when there is none.
    public static string? NearestConfig(string documentPath)
    {
        var directory = Path.GetDirectoryName(documentPath);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory, ".editorconfig");
            if (File.Exists(candidate))
                return candidate;

            directory = Path.GetDirectoryName(directory);
        }

        return null;
    }

    // Sets the severity of the rule. An existing entry is replaced in place, a missing one is added directly below the
    // [*.scs] header, and a file without that header gets the section at its end. The line endings of the file are kept.
    public static string SetSeverity(string text, string ruleId, string severity)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var key = $"socordia_diagnostic.{ruleId}.severity";
        var assignment = $"{key} = {severity}";

        var existing = lines.FindIndex(line => IsAssignment(line, key));
        if (existing >= 0)
        {
            lines[existing] = assignment;
            return string.Join(newline, lines);
        }

        var header = lines.FindIndex(line => string.Equals(line.Trim(), Section, StringComparison.OrdinalIgnoreCase));
        if (header >= 0)
        {
            lines.Insert(header + 1, assignment);
            return string.Join(newline, lines);
        }

        var body = text.TrimEnd('\r', '\n');
        var prefix = body.Length == 0 ? string.Empty : body + newline + newline;

        return prefix + Section + newline + assignment + newline;
    }

    private static bool IsAssignment(string line, string key)
    {
        var trimmed = line.Trim();
        var equals = trimmed.IndexOf('=');

        return equals > 0 && string.Equals(trimmed[..equals].Trim(), key, StringComparison.OrdinalIgnoreCase);
    }
}