namespace Socordia.LSP.Core;

// Orders each run of consecutive import lines alphabetically, ignoring case. The formatter and the sort command share it,
// so both put the imports in the same order.
public static class ImportSorting
{
    public static List<string> Sort(List<string> lines)
    {
        var result = new List<string>(lines.Count);
        var index = 0;

        while (index < lines.Count)
        {
            if (!IsImport(lines[index]))
            {
                result.Add(lines[index++]);
                continue;
            }

            var run = new List<string>();
            while (index < lines.Count && IsImport(lines[index]))
                run.Add(lines[index++]);

            run.Sort(StringComparer.OrdinalIgnoreCase);
            result.AddRange(run);
        }

        return result;
    }

    private static bool IsImport(string line) => line.TrimStart().StartsWith("import ", StringComparison.Ordinal)
        || line.TrimStart() == "import";
}