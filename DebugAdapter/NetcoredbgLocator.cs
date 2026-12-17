namespace Socordia.DebugAdapter;

// Finds the netcoredbg executable: an explicit environment override first, then the copy shipped beside the adapter,
// then PATH. A missing binary is reported by the adapter so the editor shows a useful launch error instead of hanging.
public static class NetcoredbgLocator
{
    public const string EnvironmentVariable = "SOCORDIA_NETCOREDBG";

    public static string? Find()
    {
        var configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var baseDirectory = AppContext.BaseDirectory;
        foreach (var relative in new[]
                 {
                     Path.Combine("netcoredbg", "netcoredbg.exe"),
                     Path.Combine("netcoredbg", "netcoredbg"),
                     "netcoredbg.exe",
                     "netcoredbg"
                 })
        {
            var candidate = Path.Combine(baseDirectory, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "netcoredbg.exe", "netcoredbg" })
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }
}
